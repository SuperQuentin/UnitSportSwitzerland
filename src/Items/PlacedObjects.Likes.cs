using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Items;

/// <summary>
/// Likes on gadgets left in the world (#3291, the strand): a client reports a use or a thumbs-up, the server checks who it
/// is (a proven identity other than the owner's), that its published body is there, and the day's limits, then counts it on
/// the object, tells the owner (grouped; once at the next join when away) and shows the count to everyone.
/// Offline alone there is nobody to like, so nothing is counted or shown. Docs: <c>docs/notes/items/likes.md</c>.
/// </summary>
public partial class PlacedObjects
{
    /// <summary>How long likes are gathered before the owner is told.</summary>
    private const double GroupSeconds = 3.0, AwayDelay = 2.0;
    /// <summary>A thumbs-up: this near, and within 75° of where the body faces.</summary>
    public const float ThumbReach = 6f;
    private const float FacingCos = 0.26f;

    private readonly Dictionary<long, LikeLedger> _likes = new();
    private Dictionary<string, AwayLikes> _away = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (LikeBatch Batch, AwayLikes Kept, double Due)> _batches = new(StringComparer.Ordinal);
    private readonly List<(long Peer, string Id, double Due)> _awayDue = new();

    /// <summary>Server: the town near a place for the owner's summary, "" for none.</summary>
    public Func<GlobalPos, string>? PlaceNameOf { get; set; }

    /// <summary>Client: a line about likes arrived (checks read it); it is toasted here.</summary>
    public string LastLikeToast { get; private set; } = "";
    /// <summary>Client: how many such lines arrived.</summary>
    public int LikeToasts { get; private set; }

    public int LikesOn(long id) => _likes.TryGetValue(id, out var l) ? l.Total : 0;

    /// <summary>What a likeable kind is called, null for a kind that earns none.</summary>
    public static string? GadgetName(PlacedKind kind) => kind switch
    {
        PlacedKind.Zipline => "zipline",
        PlacedKind.RopeLadder => "rope ladder",
        PlacedKind.Trampoline => "trampoline",
        PlacedKind.LaunchPad => "launch pad",
        PlacedKind.CamoNet => "camo net",
        PlacedKind.HayHideout => "hay hideout",
        PlacedKind.Campfire => "campfire",
        _ => null,
    };

    /// <summary>
    /// Whether <paramref name="me"/> is at <paramref name="o"/> within <paramref name="reach"/> metres: at either post of a
    /// zipline, anywhere along a ladder.
    /// </summary>
    private static bool IsAt(PlacedObject o, GlobalPos me, float reach)
    {
        if (me.Body != o.At.Body) return false;
        if (o.Kind == PlacedKind.RopeLadder)
            return me.HorizontalDistanceTo(o.At) <= reach && me.Alt <= o.At.Alt + 2
                && me.Alt >= o.At.Alt - (Build.Gadgets.LadderLength(o.Payload) ?? Build.Gadgets.LadderMax) - 2;
        return me.DistanceTo(o.At) <= reach
            || o.Kind == PlacedKind.Zipline && Build.Gadgets.ZipTop(o.Payload) is { } top && me.DistanceTo(top) <= reach;
    }

    /// <summary>How near the object a body using it is, the published position's lag included.</summary>
    private static float UseReach(PlacedKind kind) => kind switch
    {
        PlacedKind.Trampoline => 8f,
        PlacedKind.Zipline or PlacedKind.LaunchPad => 6f,
        PlacedKind.Campfire => 5f,
        PlacedKind.RopeLadder => 3f,
        _ => 4f,
    };

    // ---- client -----------------------------------------------------------------------------------

    /// <summary>This player used a gadget (rode it, bounced on it, sat in it): the server decides whether it is a like.</summary>
    public void ReportUse(long id)
    {
        if (Online) RpcId(1, MethodName.AskUse, id);
    }

    /// <summary>
    /// The local player showed a thumbs-up: turned to where it looks, at the nearest gadget in front within reach, if any.
    /// Told to the server a moment later, once the turn has been published.
    /// </summary>
    public void ThumbsUp(Player.FootPlayer player)
    {
        player.FaceTheView();
        if (!Online) return;
        var forward = -player.GlobalTransform.Basis.Z;
        long best = 0;
        float bestD = ThumbReach - 0.5f;
        foreach (var o in _objects.Values)
        {
            if (GadgetName(o.Kind) == null || o.Owner == MatchOwner) continue;
            var to = o.WorldTransform(_origin).Origin - player.GlobalPosition;
            Consider(to, o.Id);
            if (o.Kind == PlacedKind.Zipline && Build.Gadgets.ZipTop(o.Payload) is { } top)
                Consider(_origin.ToWorld(top) - player.GlobalPosition, o.Id);
        }
        if (best == 0) return;
        GetTree().CreateTimer(0.4).Timeout += () =>
        {
            if (IsInstanceValid(this) && Online) RpcId(1, MethodName.AskThumb, best);
        };

        void Consider(Vector3 to, long id)
        {
            var flat = to with { Y = 0 };
            float d = to.Length();
            if (d < bestD && (flat.Length() < 1f || flat.Normalized().Dot(forward) > FacingCos + 0.1f)) { bestD = d; best = id; }
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void LikesAt(long id, int likes)
    {
        if (!_likes.TryGetValue(id, out var l)) _likes[id] = l = new LikeLedger();
        l.Total = likes;
        ShowLikes(id);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void LikeTold(string text)
    {
        LastLikeToast = text;
        LikeToasts++;
        GD.Print($"[likes] told: {text}");
        Toast(text);
    }

    /// <summary>On the item toast; at a join it may not be up yet, so it is tried again.</summary>
    private void Toast(string text)
    {
        if (ItemController.Instance is { } items) { items.Toast(text, 6f); return; }
        if (IsInsideTree())
            GetTree().CreateTimer(1.0).Timeout += () => { if (IsInstanceValid(this)) Toast(text); };
    }

    // ---- the label near a gadget --------------------------------------------------------------------

    private const string LikeLabel = "LikeLabel";

    /// <summary>The owner's name and the likes over a gadget: its own nodes, hidden far off by the engine, redrawn on change only.</summary>
    private void AddLabels(PlacedObject o, Node3D node)
    {
        // offline alone there is nobody to like: nothing shows
        if (!_networked || o.Owner == MatchOwner || GadgetName(o.Kind) == null) return;
        float height = o.Kind switch
        {
            PlacedKind.Zipline => Build.Gadgets.PostHeight + 0.55f,
            PlacedKind.RopeLadder => 0.9f,
            PlacedKind.CamoNet => 2.5f,
            PlacedKind.HayHideout => 2.0f,
            _ => 1.5f,
        };
        node.AddChild(Label(LikeLabel, new Vector3(0, height, 0)));
        if (o.Kind == PlacedKind.Zipline && Build.Gadgets.ZipTop(o.Payload) is { } top)
            node.AddChild(Label(LikeLabel + "High", node.Transform.AffineInverse() * (_origin.ToWorld(top) + Vector3.Up * height)));
        ShowLikes(o.Id, node);
    }

    private static Label3D Label(string name, Vector3 at)
    {
        var label = new Label3D
        {
        Name = name, Position = at, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, PixelSize = 0.006f,
        Font = Ui.UiTheme.Bold, FontSize = 48, OutlineSize = 16, Modulate = Ui.UiTheme.Text, OutlineModulate = new Color(0, 0, 0, 0.75f),
        VisibilityRangeEnd = 12f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        Styles.ZoomRanges.Track(label);
        return label;
    }

    private void ShowLikes(long id, Node3D? node = null)
    {
        if (node == null && !_visuals.TryGetValue(id, out node)) return;
        if (!IsInstanceValid(node) || !_objects.TryGetValue(id, out var o)) return;
        int n = LikesOn(id);
        string text = $"{o.Owner}'s {GadgetName(o.Kind)}" + (n > 0 ? $"\n{n} {(n == 1 ? "like" : "likes")}" : "");
        foreach (var child in node.GetChildren())
            if (child is Label3D label && label.Name.ToString().StartsWith(LikeLabel, StringComparison.Ordinal) && label.Text != text)
                label.Text = text;
    }

    // ---- server -----------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskUse(long id) => ServeLike(Multiplayer.GetRemoteSenderId(), id, thumb: false);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskThumb(long id)
    {
        long peer = Multiplayer.GetRemoteSenderId();
        // the limit is the one refusal worth saying: the rest is a gesture at one's own or nothing
        if (ServeLike(peer, id, thumb: true) is { } why && why == LimitReached) RpcId(peer, MethodName.LikeTold, why);
    }

    private const string LimitReached = "That was today's last thumbs-up for this one.";

    /// <summary>
    /// Server: one like of <paramref name="peer"/> for object <paramref name="id"/>, or why not. Public for a server-run bot
    /// (#837), which the rules refuse: bots give no likes.
    /// </summary>
    public string? ServeLike(long peer, long id, bool thumb)
    {
        if (!_server || PlayerIds.Server is not { } ids) return "Nobody to like.";
        if (!_objects.TryGetValue(id, out var o) || GadgetName(o.Kind) is not { } gadget) return "It is not there any more.";
        if (ids.IdOf(peer) is not { } user || !LikeRules.CanLike(o.Owner, user)) return "Not for your own, or before you are known.";
        if (GetNodeOrNull<Player.FootPlayer>("../Players/" + peer) is not { } body || body.Ride != Player.RideKind.OnFoot) return "Too far away.";
        var me = body.Global;
        if (!IsAt(o, me, thumb ? ThumbReach : UseReach(o.Kind))) return "Too far away.";
        if (thumb && !Facing(body, o)) return "Face it.";
        if (o.Kind == PlacedKind.Campfire && !Crafting.CampfireClock.Burning(o.Payload, World.WorldClock.EnvNow)) return "The fire is out.";

        if (!_likes.TryGetValue(id, out var ledger)) _likes[id] = ledger = new LikeLedger();
        int day = LikeRules.Today();
        if (!ledger.TryLike(LikeRules.Person(user), day, thumb)) { return thumb ? LimitReached : "Already liked today."; }

        string who = ids.NameOf(peer) is { Length: > 0 } name ? name : "Someone";
        string place = PlaceNameOf?.Invoke(o.At) ?? "";
        GD.Print($"[likes] {who} {(thumb ? "gave a thumbs-up to" : "used")} {gadget} #{id} of {OwnerShown(o.Owner)}: {ledger.Total}");
        AddProgress(peer, s => s.Given++);

        // the owner: now if it is on, else kept for the next join
        long owner = ids.PeerOf(o.Owner);
        if (owner != 0)
        {
            if (!_batches.TryGetValue(o.Owner, out var b)) _batches[o.Owner] = b = (new LikeBatch(), new AwayLikes(), GameClock.Now + GroupSeconds);
            b.Batch.Add(who, gadget, thumb);
            b.Kept.Add(id, gadget, place, ledger.Total);
            SetProcess(true);
        }
        else AwayOf(o.Owner).Add(id, gadget, place, ledger.Total);

        Save();
        foreach (int p in Multiplayer.GetPeers())
            RpcId(p, MethodName.LikesAt, id, ledger.Total);
        return null;
    }

    private AwayLikes AwayOf(string owner)
    {
        if (!_away.TryGetValue(owner, out var a)) _away[owner] = a = new AwayLikes();
        return a;
    }

    private bool Facing(Player.FootPlayer body, PlacedObject o)
    {
        var forward = -new Basis(Vector3.Up, body.WorldYaw).Z;
        var from = _origin.ToWorld(body.Global);
        if (Faces(_origin.ToWorld(o.At) - from)) return true;
        return o.Kind == PlacedKind.Zipline && Build.Gadgets.ZipTop(o.Payload) is { } top && Faces(_origin.ToWorld(top) - from);

        bool Faces(Vector3 to)
        {
            var flat = to with { Y = 0 };
            return flat.Length() < 1f || flat.Normalized().Dot(forward) > FacingCos;
        }
    }

    /// <summary>The owner's totals, counted once: when it is told (online or at its next join).</summary>
    private static void Receive(long peer, AwayLikes likes) => AddProgress(peer, s =>
    {
        foreach (var t in likes.Objects.Values) s.Receive(t.Count, t.Gadget, t.Place, t.Total);
    });

    private static void AddProgress(long peer, Action<StrandProgress> change)
    {
        if (AdventureService.Instance is not { } adventure || !adventure.Active(peer) || adventure.Progress(peer) is not { } progress) return;
        change(progress.Get(StrandProgress.Section));
        adventure.Touch(peer, StrandProgress.Section);
    }

    /// <summary>Server: an owner is known: what came while it was away is told, a moment later (its progress and HUD are up by then).</summary>
    private void QueueAway(long peer, string id)
    {
        _awayDue.Add((peer, id, GameClock.Now + AwayDelay));
        SetProcess(true);
    }

    private void TellAway(long peer, string id)
    {
        if (PlayerIds.Server?.IdOf(peer) != id || !_away.Remove(id, out var away) || away.Count == 0) return;
        string text = away.Text();
        Receive(peer, away);
        AddProgress(peer, s => s.Away = text);
        RpcId(peer, MethodName.LikeTold, text);
        Save();
    }

    public override void _Process(double delta)
    {
        double now = GameClock.Now;
        for (int i = _awayDue.Count - 1; i >= 0; i--)
        {
            if (now < _awayDue[i].Due) continue;
            var (peer, id, _) = _awayDue[i];
            _awayDue.RemoveAt(i);
            TellAway(peer, id);
        }
        string? due = null;
        foreach (var (owner, b) in _batches)
            if (now >= b.Due) { due = owner; break; }
        if (due != null && _batches.Remove(due, out var batch))
        {
            long peer = PlayerIds.Server?.PeerOf(due) ?? 0;
            if (peer != 0)
            {
                Receive(peer, batch.Kept);
                RpcId(peer, MethodName.LikeTold, batch.Batch.Text());
            }
            else
            {
                // it left before hearing: the summary at the next join says it, and counts it then
                var away = AwayOf(due);
                foreach (var (key, t) in batch.Kept.Objects)
                    for (int i = 0; i < t.Count; i++) away.Add(long.Parse(key, System.Globalization.CultureInfo.InvariantCulture), t.Gadget, t.Place, t.Total);
                Save();
            }
        }
        if (_awayDue.Count == 0 && _batches.Count == 0) SetProcess(false);
    }
}
