using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What goes on outside (#2342, phase 3, <c>docs/notes/occasions/festival-furcon.md</c> "Outdoors"): the soak of a fursuit in the terrace's
/// pool and its drying, and the group walk. The authority judges once a second beside the insides (<see cref="OutsideStep"/>): where each
/// adventuring peer stands against the pool (<see cref="TerraceLayout.InPool"/>, with its body swimming), the lamp and the lounge fans
/// (<see cref="SoakRules"/>); and the walk's lead, held as a clock-derived position along the route (<see cref="WalkRun"/>). The wire carries a
/// soak flag to its owner on change (<c>TellSoaked</c>, which sets <see cref="FootPlayer.Soaked"/>, replicated from there), the walk's state to
/// everyone on change only (<c>TellWalk</c>: the lead's metres at that moment and whether it moves, every client reads the lead's place off its clock), a
/// join as one request and a group photo as one request.
/// </summary>
public partial class FurconService
{
    // ---- the soak ------------------------------------------------------------------------------------

    private readonly Dictionary<long, float> _wet = [];
    private readonly HashSet<long> _soaked = [];

    /// <summary>Authority: the soak flags set or cleared since start (checks).</summary>
    public int SoakChanges { get; private set; }

    /// <summary>Authority: whether a peer's suit is soaked now.</summary>
    public bool SoakedOf(long peer) => _soaked.Contains(peer);

    /// <summary>Authority: a peer's wetness now, 0..1 (checks).</summary>
    public float WetOf(long peer) => _wet.GetValueOrDefault(peer);

    /// <summary>Authority: sets a peer's wetness (checks start from soaked with it).</summary>
    public void SetWet(long peer, float wet) => _wet[peer] = Math.Clamp(wet, 0f, 1f);

    private void SoakStep(double dt)
    {
        if (Site is not { } site) return;
        foreach (long peer in _adventure.Peers.ToArray())
        {
            if (!_adventure.Active(peer) || BodyOf?.Invoke(peer) is not { } body || !GodotObject.IsInstanceValid(body)) continue;
            bool suit = !string.IsNullOrEmpty(body.FursuitCode);
            var inside = FurconInteriors.Where(peer);
            double east = 0, north = 0;
            bool placed = _adventure.PositionOf?.Invoke(peer) is { } at && site.Pos.HorizontalDistanceTo(at) < 400;
            if (placed) (east, north, _) = site.Pos.OffsetTo(_adventure.PositionOf!(peer)!.Value);
            bool inPool = suit && placed && inside == null && body.PoseKind == FootPlayer.PoseSwim && TerraceLayout.InPool(east, north);
            bool dryer = placed && (inside == null ? TerraceLayout.NearLamp(east, north)
                : inside is { } w && w.Room.Type == Interiors.RoomType.FurLounge && FurconInteriors.FanNear(w));
            float before = _wet.GetValueOrDefault(peer);
            float wet = suit ? SoakRules.Step(before, inPool, dryer, (float)dt) : 0f;
            if (wet > 0 || _wet.ContainsKey(peer)) _wet[peer] = wet;
            bool was = _soaked.Contains(peer), now = SoakRules.Soaked(wet, was);
            if (now == was) continue;
            if (now) _soaked.Add(peer); else _soaked.Remove(peer);
            SoakChanges++;
            GD.Print($"[furcon] peer {peer}'s suit is {(now ? "soaked" : "dry again")}");
            SendSoaked(peer, now);
            if (now) Say(peer, "Your suit is soaked. A heat lamp on the terrace or a lounge fan dries it faster.");
        }
    }

    private void SendSoaked(long peer, bool soaked)
    {
        // a body this peer owns (offline, a bot) is set here; a remote player's owner is told and sets it, from where it replicates
        if (BodyOf?.Invoke(peer) is { } body && GodotObject.IsInstanceValid(body) && body.IsMultiplayerAuthority()) { body.Soaked = soaked; return; }
        if (_networked && peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellSoaked, soaked);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellSoaked(bool soaked)
    {
        if (BodyOf?.Invoke(_networked ? Multiplayer.GetUniqueId() : AdventureService.LocalPeer) is { } me && GodotObject.IsInstanceValid(me)) me.Soaked = soaked;
    }

    // ---- the walk (authority) --------------------------------------------------------------------------

    private WalkRun? _run;
    private string _runKey = "";
    private bool _runNight;
    private readonly Dictionary<long, WalkMember> _walkers = [];
    private readonly HashSet<string> _photoPaid = new(StringComparer.Ordinal);

    /// <summary>Authority: walk stamps given (checks).</summary>
    public int WalkStamps { get; private set; }

    /// <summary>Authority: group-photo bonuses given (checks).</summary>
    public int GroupPhotos { get; private set; }

    /// <summary>Authority: how many walk with the lead.</summary>
    public int Walkers => _walkers.Count;

    /// <summary>The walk item running now (the day's walk or the night walk), or null.</summary>
    private ProgrammeItem? WalkItem => State.Now.FirstOrDefault(i => i.Activity is FurconActivity.Walk or FurconActivity.NightWalk);

    private void OutsideStep(double dt)
    {
        SoakStep(dt);
        WalkStep(dt);
    }

    private void ResetOutside()
    {
        foreach (long peer in _soaked.ToArray()) SendSoaked(peer, false);
        _soaked.Clear();
        _wet.Clear();
        EndWalk();
    }

    private void WalkStep(double dt)
    {
        var item = WalkItem;
        if (item == null || Site is not { } site)
        {
            if (_run != null) EndWalk();
            return;
        }
        string key = $"{State.Day}|{item.Activity}";
        if (_run == null || _runKey != key)
        {
            if (_run != null || _runKey != key) { _walkers.Clear(); _photoPaid.Clear(); }
            if (_runKey == key && _run == null) return;   // it finished: one walk a window
            _run = WalkRoute.Run();
            _runKey = key;
            _runNight = item.Activity == FurconActivity.NightWalk;
            PublishWalk();
        }
        var run = _run!;
        if (run.Done) return;
        // who still walks: within reach of the lead's stretch of the route; the lag of the farthest
        double behind = 0;
        foreach (long peer in _walkers.Keys.ToArray())
        {
            var m = _walkers[peer];
            if (_adventure.PositionOf?.Invoke(peer) is not { } at || !_adventure.Active(peer) && BodyOf?.Invoke(peer) is not { Bot: true }) { _walkers.Remove(peer); continue; }
            var (east, north, _) = site.Pos.OffsetTo(at);
            var (along, off) = run.Path.ProjectNear(east, north, run.Along, 80);
            if (off > WalkRules.OffPathMax) { _walkers.Remove(peer); Say(peer, "You left the walk."); continue; }
            m.Along = along;
            behind = Math.Max(behind, run.Along - along);
        }
        var ev = run.Step(dt, _walkers.Count, behind);
        switch (ev)
        {
            case WalkEvent.Started:
                GD.Print($"[furcon] the {(_runNight ? "night " : "")}walk sets off with {_walkers.Count}");
                foreach (long p in _walkers.Keys) Say(p, "The walk sets off. Stay close to the lead.");
                break;
            case WalkEvent.ArrivedAtStop:
                foreach (var (peer, m) in _walkers)
                {
                    if (_adventure.PositionOf?.Invoke(peer) is not { } at) continue;
                    var (e2, n2, _) = site.Pos.OffsetTo(at);
                    var stop = run.Path.Point(WalkRoute.StopPoints[run.AtStop]);
                    if (Math.Sqrt((e2 - stop.East) * (e2 - stop.East) + (n2 - stop.North) * (n2 - stop.North)) <= WalkRules.StopReach) m.Stops.Add(run.AtStop);
                }
                GD.Print($"[furcon] the walk is at stop {run.AtStop}: {_walkers.Values.Count(m => m.Stops.Contains(run.AtStop))} of {_walkers.Count} there");
                foreach (long p in _walkers.Keys) Say(p, "A photo stop: take a group photo!");
                break;
            case WalkEvent.Waiting:
                GD.Print($"[furcon] the lead waits: the farthest member is {behind:F0} m behind at {run.Along:F0} m ({string.Join(", ", _walkers.Select(w => $"{w.Key}: along {w.Value.Along:F0}, pos {(_adventure.PositionOf?.Invoke(w.Key) is { } q ? $"{site.Pos.OffsetTo(q).East:F0},{site.Pos.OffsetTo(q).North:F0}" : "none")}"))}; lead at {run.Path.At(run.Along).East:F0},{run.Path.At(run.Along).North:F0})");
                break;
            case WalkEvent.Finished:
                FinishWalk(run);
                break;
        }
        if (ev != WalkEvent.None) PublishWalk();
    }

    private void FinishWalk(WalkRun run)
    {
        foreach (var (peer, m) in _walkers)
        {
            if (!WalkRules.Walked(m, run.Stops, m.Along, run.Path.Length) || m.Paid) continue;
            m.Paid = true;
            bool bot = BodyOf?.Invoke(peer)?.Bot == true;
            int got = bot ? 0 : _festivals.Award(peer, FurconBrand.Id, WalkRules.StampBatzen, "walk", FestivalCatalog.FurconWalkGame);
            WalkStamps++;
            GD.Print($"[furcon] walk stamp for peer {peer}: +{got}");
            Say(peer, got > 0 ? "You walked it to the end: Batzen for the stamp." : "You walked it to the end.");
        }
        _walkers.Clear();
    }

    private void EndWalk()
    {
        _run = null;
        _runKey = "";
        _walkers.Clear();
        _photoPaid.Clear();
        PublishWalk();
    }

    /// <summary>Authority: the walk's metres from the route's start, for a check (-1 when no walk runs).</summary>
    public double WalkAlong => _run?.Along ?? -1;

    /// <summary>Authority: the walk run (checks).</summary>
    public WalkRun? WalkRunNow => _run;

    // ---- joining ----------------------------------------------------------------------------------------

    /// <summary>
    /// Authority: a peer joins the walk: it must be open (a walk item runs, the lead not done), the peer on site within <see cref="WalkRules.JoinReach"/> of the
    /// lead (before it sets off, of the start). A night walk hands out a torch (a Halloween night's adds a lantern). Null when joined, else why not. A bot may call it.
    /// </summary>
    public string? ServeJoinWalk(long peer)
    {
        if (!Authority) return "Not here.";
        if (_run == null || Site is not { } site || WalkItem == null) return "No walk is on.";
        if (_run.Done) return "The walk is over.";
        if (_walkers.ContainsKey(peer)) return "You are on the walk.";
        if (BodyOf?.Invoke(peer) is not { } body || !GodotObject.IsInstanceValid(body) || _adventure.PositionOf?.Invoke(peer) is not { } at) return "No one there.";
        var (e, n, _) = site.Pos.OffsetTo(at);
        var lead = _run.Path.At(_run.Along);
        if (Math.Sqrt((e - lead.East) * (e - lead.East) + (n - lead.North) * (n - lead.North)) > WalkRules.JoinReach) return "Get closer to the walk's lead.";
        _walkers[peer] = new WalkMember { Along = _run.Along };
        GD.Print($"[furcon] peer {peer} joins the {(_runNight ? "night " : "")}walk ({_walkers.Count})");
        // a night walk hands out a torch, once a walk each (a Halloween night adds the lantern: the lampion, held the same way)
        if (_runNight && !body.Bot && _photoPaid.Add($"{peer}|{_runKey}|light"))
        {
            _adventure.Grant(peer, new Item(ItemId.Torch, 1), "furcon:nightwalk");
            if (State.Halloween) _adventure.Grant(peer, new Item(ItemId.Lampion, 1), "furcon:nightwalk");
        }
        Say(peer, _runNight ? "You join the night walk. Hold your light up." : "You join the walk.");
        PublishWalk();
        return null;
    }

    /// <summary>Client: asks to join the walk; the answer is a toast.</summary>
    public void AskJoinWalk()
    {
        if (Authority) { if (ServeJoinWalk(AdventureService.LocalPeer) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskJoinWalkRpc);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskJoinWalkRpc()
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeJoinWalk(peer) is { } why) Say(peer, why);
    }

    // ---- the group photo ------------------------------------------------------------------------------------

    /// <summary>
    /// Authority: the group photo of a member standing at a photo stop while the lead is there: one bonus for each suit in the frame past the first, once
    /// per stop (<see cref="WalkRules.PhotoBonus"/>). The camera's aim is a compass bearing from true north. Null when paid, else why not.
    /// </summary>
    public string? ServeGroupPhoto(long peer, float yawDeg, float pitchDeg, float fovDeg)
    {
        if (!Authority) return "Not here.";
        if (_run is not { AtStop: >= 0 } run || Site is not { } site) return "Group photos count at a photo stop of the walk.";
        if (!_walkers.TryGetValue(peer, out var m) || !m.Stops.Contains(run.AtStop)) return "Walk with the group to the photo stop first.";
        if (!float.IsFinite(yawDeg) || !float.IsFinite(pitchDeg) || fovDeg is < 1 or > 120) return "No such photo.";
        if (!_photoPaid.Add($"{peer}|{_runKey}|{run.AtStop}")) return "You have taken this stop's group photo.";
        if (_adventure.PositionOf?.Invoke(peer) is not { } me || BodyOf?.Invoke(peer) is not { } body) return "No one there.";
        int suits = string.IsNullOrEmpty(body.FursuitCode) ? 0 : 1;
        foreach (long other in _walkers.Keys)
        {
            if (other == peer || BodyOf?.Invoke(other) is not { } ob || string.IsNullOrEmpty(ob.FursuitCode) || _adventure.PositionOf?.Invoke(other) is not { } at) continue;
            var (dx, dy, dz) = me.OffsetTo(at);
            if (WalkRules.InFrame(dx, dy, dz, yawDeg, pitchDeg, fovDeg)) suits++;
        }
        int bonus = WalkRules.PhotoBonus(suits);
        GroupPhotos++;
        int got = bonus > 0 && !body.Bot ? _festivals.Award(peer, FurconBrand.Id, bonus, "group photo", FestivalCatalog.FurconWalkGame) : 0;
        GD.Print($"[furcon] peer {peer}: group photo with {suits} suits at stop {run.AtStop}: +{got}");
        Say(peer, suits > 1 ? $"A group photo with {suits} suits{(got > 0 ? $": +{got} Batzen" : "")}." : "A lone suit is a selfie: get more of the group in the frame.");
        return null;
    }

    /// <summary>Client: reports a photo just taken (the camera's aim, a compass bearing from true north); the server judges a group photo at a stop.</summary>
    public void ReportGroupPhoto(float yawDeg, float pitchDeg, float fovDeg)
    {
        if (!Walk.Open || Walk.AtStop < 0) return;
        if (Authority) { if (ServeGroupPhoto(AdventureService.LocalPeer, yawDeg, pitchDeg, fovDeg) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskGroupPhotoRpc, yawDeg, pitchDeg, fovDeg);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskGroupPhotoRpc(float yawDeg, float pitchDeg, float fovDeg)
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeGroupPhoto(peer, yawDeg, pitchDeg, fovDeg) is { } why) Say(peer, why);
    }

    // ---- the walk as a client has it -------------------------------------------------------------------------------

    /// <summary>The walk as every peer shows it: whether one is open, the lead's metres and whether it moves at the moment <see cref="T0"/> (local seconds), the stop it is at (-1 none), who walks.</summary>
    public sealed record WalkView(bool Open, bool Night, double Along, bool Moving, int AtStop, int Members, bool Mine, double T0)
    {
        public static readonly WalkView Closed = new(false, false, 0, false, -1, 0, false, 0);

        /// <summary>The lead's metres along the route now.</summary>
        public double AlongNow(double now) => Math.Min(WalkRoute.Path().Length, Along + (Moving ? Math.Max(0, now - T0) * WalkRules.Pace : 0));
    }

    private static readonly WalkPath RoutePath = WalkRoute.Path();

    /// <summary>The walk now (the authority's own, or what it last told this client).</summary>
    public WalkView Walk { get; private set; } = WalkView.Closed;

    /// <summary>Raised on the main thread when <see cref="Walk"/> changes.</summary>
    public event Action? WalkChanged;

    /// <summary>The lead's place now (null when no walk is open or no site).</summary>
    public GlobalPos? LeadAt()
    {
        if (!Walk.Open || Site is not { } site) return null;
        var (e, n) = RoutePath.At(Walk.AlongNow(Time.GetTicksMsec() / 1000.0));
        return site.Pos.Moved(e, n);
    }

    /// <summary>Walk messages sent to peers since start, authority (checks).</summary>
    public int WalkMessages { get; private set; }

    private void PublishWalk()
    {
        var run = _run;
        bool moving = run is { Started: true, Done: false, Waiting: false, AtStop: < 0 };
        var open = run != null && !run.Done && WalkItem != null;
        double t0 = Time.GetTicksMsec() / 1000.0;
        // the finished walk stays open for a moment as a closed one: the lead is at the end, still
        var view = run == null ? WalkView.Closed : new WalkView(open, _runNight, run.Along, moving, run.AtStop, _walkers.Count, _walkers.ContainsKey(AdventureService.LocalPeer), t0);
        if (view == Walk) return;
        Walk = view;
        WalkChanged?.Invoke();
        if (!_networked) return;
        foreach (long peer in _adventure.Peers)
            if (peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer))
            {
                RpcId(peer, MethodName.TellWalk, view.Open, view.Night, (float)view.Along, view.Moving, view.AtStop, view.Members, _walkers.ContainsKey(peer));
                WalkMessages++;
            }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellWalk(bool open, bool night, float along, bool moving, int atStop, int members, bool mine)
    {
        if (!float.IsFinite(along) || atStop < -1 || atStop > 8 || members is < 0 or > 400) return;
        var view = new WalkView(open, night, Math.Clamp(along, 0, RoutePath.Length), moving, atStop, members, mine, Time.GetTicksMsec() / 1000.0);
        if (view == Walk) return;
        Walk = view;
        WalkChanged?.Invoke();
    }
}
