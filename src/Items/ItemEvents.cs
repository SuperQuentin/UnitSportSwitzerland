using Godot;
using UnitSport.Audio;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>What a held item just did, once. Append new kinds at the end: the value goes over the wire.</summary>
public enum ItemEventKind
{
    None = 0,
    /// <summary>A shotgun blast. Position = muzzle, direction = where it points.</summary>
    Shot = 1,
    /// <summary>A camera flash. Position = the camera, direction = where it looks.</summary>
    PhotoFlash = 2,
    /// <summary>
    /// A weapon hit a player (#178). Position = the hit point, direction = the shot, extra =
    /// <see cref="PlayerHits.Hit"/>. Delivered to the victim only, and only while PvP is on.
    /// </summary>
    Hit = 3,
    /// <summary>A flare fired into the sky (#198). Position = the muzzle; it climbs and burns red.</summary>
    Flare = 4,
    /// <summary>
    /// A thrown item hit a player (#261). Position = where, direction = the item's velocity, extra =
    /// <see cref="ThrowHits.Bonk"/>. Relayed to everyone near: all play the reaction, the victim takes it.
    /// </summary>
    Bonk = 5,
    /// <summary>An alphorn blown (#478). Position = the bell; heard far (<see cref="SwissItems.OnHorn"/>).</summary>
    Horn = 6,
    /// <summary>A fondue set out (#478). Position = the pot; everyone near eats (<see cref="SwissItems.OnFondue"/>).</summary>
    Fondue = 7,
    /// <summary>A smoke canister landed (#478). Position = where; a cloud on every peer (<see cref="SwissItems.OnSmoke"/>).</summary>
    Smoke = 8,
    /// <summary>A fishing float landed (#493). Position = where; no direction (<see cref="Fishing.FishingVisuals.OnCast"/>).</summary>
    FishCast = 9,
    /// <summary>A fishing line came in (#493). Position = the float; extra = "", "snap" or the item id landed.</summary>
    FishEnd = 10,
    /// <summary>A bottled gust landed (#1227). Position = where; an updraft column for 20 s on every peer (<c>Adventure.Rewards.GustFx.OnGust</c>).</summary>
    Gust = 11,
    /// <summary>A handful of Räppli thrown (#1357). Position = the hand; direction = the aim; paper on every peer (<c>Occasions.Festivals.Fasnacht.RaeppliFx.OnConfetti</c>).</summary>
    Confetti = 12,
    /// <summary>
    /// A birthday wish or gift (#1423). Position = over the birthday player's head; extra = "gift" or the wisher's name. Paper and a chime on
    /// every peer near (<c>Occasions.Birthdays.BirthdayFx.OnWish</c>); a wish is the server's (<c>BirthdayService.ServeWish</c>), a gift the owner's.
    /// </summary>
    BirthdayWish = 13,
    /// <summary>A sky balloon burst (#3293). Position = the balloon; no direction (<see cref="Balloons.OnPop"/>).</summary>
    BalloonPop = 14,
    // 16 is another branch's
    /// <summary>
    /// The smart binoculars' terrain scan (#3292). Position = the scanner, direction = where it looks. Each peer works
    /// the marks out from its own terrain (<see cref="TerrainScanner.OnPulse"/>).
    /// </summary>
    ScanPulse = 15,
}

/// <summary>
/// One item event as a handler sees it. <see cref="Peer"/> is the owner (the RPC sender online,
/// 1 offline); <see cref="Local"/> is true on the owner's own machine.
/// </summary>
public readonly record struct ItemEvent(long Peer, ItemEventKind Kind, Vector3 Position, Vector3 Direction,
    string Extra, bool Local);

/// <summary>
/// One-shot, client-authoritative events of held items — a shot, a flash — at <c>World/ItemEvents</c>
/// on the server and every client (RPCs route by node path).
///
/// <para>
/// The owner calls <see cref="Send"/>: it runs the kind's handler here at once (the owner sees and
/// hears the 3D effect too), then goes to the server, which relays it to the peers that can see the
/// owner (<c>Net/InterestService</c>) — exactly as combat tracers are relayed. The server runs no
/// handler and draws nothing. Offline only the local handler runs.
/// </para>
///
/// <para>
/// A remote event is drawn at the owner's <i>body</i> as this peer shows it (hand + barrel along
/// the direction), not at the sent position, so the flash sits on the interpolated gun rather than
/// a few centimetres ahead of it. Handlers: <see cref="Register"/>; the docs are
/// <c>docs/notes/items/item-net-events.md</c>.
/// </para>
/// </summary>
public partial class ItemEvents : Node
{
    public const string NodeName = "ItemEvents";

    /// <summary>A sender this far from its own body is not believed (server side).</summary>
    private const float MaxOffset = 30f;
    private const int MaxExtra = 256;

    public static ItemEvents? Instance { get; private set; }

    /// <summary>Raised on every peer that runs an event (owner included), after its handler. For probes and logs.</summary>
    public static event Action<ItemEvent>? Received;
    /// <summary>Drops the subscribers a world left behind when it was freed (<see cref="Core.WorldStatics"/>).</summary>
    internal static void ResetEvents() => Received = null;

    private static readonly Dictionary<ItemEventKind, Action<ItemEvents, ItemEvent>> Handlers = new()
    {
        [ItemEventKind.Shot] = (n, e) => n.ShotEffect(e),
        [ItemEventKind.PhotoFlash] = (n, e) => n.FlashEffect(e),
        [ItemEventKind.Hit] = PlayerHits.OnHit,
        [ItemEventKind.Flare] = (n, e) => n.FlareEffect(e),
        [ItemEventKind.Bonk] = ThrowHits.OnBonk,
        [ItemEventKind.Horn] = SwissItems.OnHorn,
        [ItemEventKind.Fondue] = SwissItems.OnFondue,
        [ItemEventKind.Smoke] = SwissItems.OnSmoke,
        [ItemEventKind.FishCast] = Fishing.FishingVisuals.OnCast,
        [ItemEventKind.FishEnd] = Fishing.FishingVisuals.OnEnd,
        [ItemEventKind.Gust] = Adventure.Rewards.GustFx.OnGust,
        [ItemEventKind.Confetti] = Occasions.Festivals.Fasnacht.RaeppliFx.OnConfetti,
        [ItemEventKind.BirthdayWish] = Occasions.Birthdays.BirthdayFx.OnWish,
        [ItemEventKind.BalloonPop] = Balloons.OnPop,
        [ItemEventKind.ScanPulse] = TerrainScanner.OnPulse,
    };

    /// <summary>
    /// Sets (or replaces) what happens when an event of <paramref name="kind"/> arrives — on the
    /// owner and on every peer it is relayed to. The handler gets this node to parent effects to.
    /// </summary>
    public static void Register(ItemEventKind kind, Action<ItemEvents, ItemEvent> handler) => Handlers[kind] = handler;

    private bool _server;
    private readonly Random _rng = new();

    /// <summary>This client's ground, for handlers that read the terrain (the terrain scan, #3292). Null on the server.</summary>
    public Terrain.IWorldGround? Ground { get; set; }

    /// <summary>This peer's origin: events go to the server and back in LV95 (#185).</summary>
    private Core.WorldOrigin _origin = null!;

    /// <summary>This peer's origin, for handlers that keep a place beyond the moment (a smoke cloud, a horn's marker).</summary>
    public Core.WorldOrigin? Origin => _origin;

    public static ItemEvents Create(Node world, Core.WorldOrigin origin, bool server)
    {
        var e = new ItemEvents { Name = NodeName, _origin = origin, _server = server };
        world.AddChild(e);
        if (!server) Instance = e;
        return e;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    private bool Online => Multiplayer.MultiplayerPeer is { } peer and not OfflineMultiplayerPeer
        && peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    /// <summary>
    /// Owner side: plays the event here and has the server relay it to everyone who can see this
    /// player. <paramref name="extra"/> is free text for the kind (≤ 256 chars).
    /// </summary>
    public void Send(ItemEventKind kind, Vector3 position, Vector3 direction, string extra = "")
    {
        if (extra.Length > MaxExtra) extra = extra[..MaxExtra];
        long me = Online ? Multiplayer.GetUniqueId() : 1;
        Run(new ItemEvent(me, kind, position, direction, extra, Local: true));
        if (!Online) return;
        // ECEF position, direction in the local east-up-south at it (#1503)
        var (x, y, z) = _origin.ToGlobal(position).ToWire();
        RpcId(1, MethodName.Relay, (int)kind, x, y, z, _origin.EnuOf(position, direction), extra);
    }

    // ---- a film's actors (the trailer director, #882) ---------------------------------------------

    private static readonly Dictionary<long, FootPlayer> Staged = new();

    /// <summary>
    /// A film's event, as if <paramref name="body"/> (one of the director's actors, no peer of its own)
    /// had sent it: played on this machine only, never relayed, under a peer id of its own so a
    /// fishing line runs from that body's rod (<see cref="StagedBody"/>).
    /// </summary>
    public void PlayAs(FootPlayer body, ItemEventKind kind, Vector3 position, Vector3 direction, string extra = "")
    {
        long peer = -1L - (long)(body.GetInstanceId() & 0x7FFFFFFF);
        Staged[peer] = body;
        Run(new ItemEvent(peer, kind, position, direction, extra, Local: false));
    }

    /// <summary>The actor a film's event came from (<see cref="PlayAs"/>), or null for a real peer.</summary>
    public static FootPlayer? StagedBody(long peer) =>
        peer < 0 && Staged.TryGetValue(peer, out var b) && IsInstanceValid(b) ? b : null;

    /// <summary>The same for a weapon: its own reach (the Fass 90's barrel is longer than the other guns').</summary>
    public static Vector3 MuzzleOf(FootPlayer player, Vector3 direction, ItemId weapon) =>
        MuzzleOf(player, direction, Fass90.Of(weapon)?.MuzzleReach ?? 0.55f);

    /// <summary>Where a held item's business end is: the hand plus <paramref name="reach"/> along the aim, else in front of the camera.</summary>
    public static Vector3 MuzzleOf(FootPlayer player, Vector3 direction, float reach = 0.55f)
    {
        // a first-person shot leaves from the eye it was aimed with, not the unseen figure's hand (#833)
        if (player.HandLocal is { } hand && (!player.BodyFromEye || XR.XrSession.Active))
            return (player.GlobalTransform * hand).Origin + direction * reach;
        // a body with no camera (a bot, a remote copy with no hand yet, #837): from the eye
        if (player.CameraOrNull is not { } cam) return player.EyePosition + direction * reach;
        return cam.GlobalPosition + direction * (reach + 0.2f) - cam.GlobalTransform.Basis.Y * 0.15f;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Relay(int kind, double x, double y, double z, Vector3 direction, string extra)
    {
        // direction stays the local east-up-south the sender gave (#1503): the server only checks its length and passes it on
        if (!_server) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (extra.Length > MaxExtra) return;
        var at = Core.GlobalPos.FromWire(x, y, z);
        if (kind == (int)ItemEventKind.Hit)
        {
            RelayHit(sender, at, direction, extra);
            return;
        }
        if (kind == (int)ItemEventKind.Bonk)
        {
            RelayBonk(sender, at, direction, extra);
            return;
        }
        // a sound somewhere the sender is not is not an item it is holding
        if (GetNodeOrNull<FootPlayer>("../Players/" + sender) is { } body && !(body.Global.DistanceTo(at) <= MaxOffset))
            return;
        ServerHeard?.Invoke(sender, (ItemEventKind)kind, at);
        var interest = GetNodeOrNull<Net.InterestService>("../" + Net.InterestService.NodeName);
        foreach (int peer in Multiplayer.GetPeers())
            if (peer != sender && interest?.ServerSees(peer, sender) != false)
                RpcId(peer, MethodName.Deliver, sender, kind, x, y, z, direction, extra);
    }

    // ---- server: a body the server runs fires (a bot, #837) ----------------------------------------

    /// <summary>
    /// Server: an item event happened (who, what, where in LV95): a player's relayed one or a bot's own.
    /// What bots hear (#837, <c>Bots/BotSenses</c>): a shot within its weapon's earshot, a horn.
    /// </summary>
    public static event Action<long, ItemEventKind, Core.GlobalPos>? ServerHeard;

    /// <summary>
    /// Server: <paramref name="shooter"/> (a bot's id) fired: every peer that sees it hears and sees the
    /// shot, as a player's own shot is relayed (<see cref="Relay"/>). World space, this server's origin.
    /// </summary>
    public void ServerSend(long shooter, ItemEventKind kind, Vector3 position, Vector3 direction, string extra = "", Core.WorldOrigin? frame = null)
    {
        if (!_server) return;
        // the bot's own frame when it is in a server region of its own (#1456)
        var at = (frame ?? _origin).ToGlobal(position);
        ServerHeard?.Invoke(shooter, kind, at);
        var (x, y, z) = at.ToWire();
        direction = (frame ?? _origin).EnuOf(position, direction);   // the wire's direction is the local east-up-south (#1503)
        var interest = GetNodeOrNull<Net.InterestService>("../" + Net.InterestService.NodeName);
        foreach (int peer in Multiplayer.GetPeers())
            if (interest?.ServerSees(peer, shooter) != false)
                RpcId(peer, MethodName.Deliver, shooter, (int)kind, x, y, z, direction, extra);
    }

    /// <summary>
    /// Server: a bot hit someone (<c>PlayerHits.Shoot</c>'s sink). The same checks as a player's hit
    /// (PvP or the mode's say, the weapon's reach and damage, the ground, its rate of fire), then to the
    /// victim: a player's machine, or a bot's body here.
    /// </summary>
    public void ServerHit(long shooter, Vector3 at, Vector3 direction, PlayerHits.Hit hit, Core.WorldOrigin? frame = null)
    {
        if (_server) RelayHit(shooter, (frame ?? _origin).ToGlobal(at), (frame ?? _origin).EnuOf(at, direction), hit.Pack());
    }

    /// <summary>Server: the fire-rate budgets of every shooter (#468).</summary>
    private readonly Combat.HitGuard _guard = new();

    /// <summary>
    /// Server: a player says it hit another. Passed on to the victim alone when PvP is on, the
    /// weapon exists and could do that much, the shooter stands by its body and the victim is
    /// within the weapon's reach of it, where the shot says; and (#468) the shot fits the weapon's
    /// rate of fire and no hill stands between the shooter's eye and the hit.
    /// </summary>
    private void RelayHit(long sender, Core.GlobalPos position, Vector3 direction, string extra)
    {
        if (PlayerHits.Hit.Parse(extra) is not { } hit || hit.Victim == sender) return;
        if (!Combat.PvpRules.Allows(sender, hit.Victim)) return;
        // the gun a shooting range lends hurts nobody (#2407)
        if (GetNodeOrNull<ShootingRange.RangeService>("../" + ShootingRange.RangeService.NodeName)?.ShootsBorrowed(sender) == true) return;
        if (Weapons.Get(hit.Weapon) is not { } weapon || hit.Damage > weapon.MaxHit + 0.5f) return;
        var shooter = GetNodeOrNull<FootPlayer>("../Players/" + Net.PlayerReplication.NodeName(sender));
        // a bot's body is npc_1_n (#837), a player's its peer id
        var victim = GetNodeOrNull<FootPlayer>("../Players/" + Net.PlayerReplication.NodeName(hit.Victim));
        if (shooter == null || victim == null || victim.Down == 1 || shooter.Down != 0) return;   // a downed victim (2) can be finished, #475
        bool bot = victim.Bot && victim.IsMultiplayerAuthority();
        // the bodies are where their owners last said (in LV95, #185): allow for a quarter second of
        // running at both ends
        const float Slack = 8f;
        if (!(shooter.Global.DistanceTo(victim.Global) <= weapon.Range + Slack)) return;
        if (!(victim.Global.DistanceTo(position) <= Slack)) return;
        // never RpcId a bot's negative id: Godot reads it as "everyone but"
        if (!bot && !Multiplayer.GetPeers().Contains((int)hit.Victim)) return;
        var eye = shooter.Global;
        if (!weapon.Melee && GetNodeOrNull<Net.InterestService>("../" + Net.InterestService.NodeName)?.Ground is { } ground
            && !Combat.HitGuard.TerrainClear(eye.Moved(0, 0, 1.6), position,
                p => ground(p.WithAlt(0))))
        {
            GD.Print(FormattableString.Invariant($"[pvp] refused peer {sender} on peer {hit.Victim}: through the ground ({hit.Weapon})"));
            return;
        }
        // wall clock (#579): a client that slowed its own simulation must not get to fire faster
        if (!_guard.TryShot(sender, (int)hit.Weapon, weapon.Interval, weapon.Pellets, hit.Victim, Core.RealClock.Now))
        {
            GD.Print(FormattableString.Invariant($"[pvp] refused peer {sender} on peer {hit.Victim}: faster than a {hit.Weapon} fires"));
            return;
        }
        GD.Print(FormattableString.Invariant($"[pvp] peer {sender} hit peer {hit.Victim} for {hit.Damage:F1} ({hit.Weapon})"));
        // a bot is run here: the server is its victim side (armour, kill credit, down or out, #837)
        if (bot) victim.ShotHit(hit.Damage, sender);
        else
        {
            var (x, y, z) = position.ToWire();
            RpcId(hit.Victim, MethodName.Deliver, sender, (int)ItemEventKind.Hit, x, y, z, direction, extra);
        }
        Combat.PvpRules.RaiseHit(sender, hit.Victim, hit.Damage);
    }

    /// <summary>
    /// Server: a player says something it threw hit another (#261). Passed on to everyone who can
    /// see the thrower or the victim when it could be true: a real throw's speed, the victim where
    /// the hit says, the thrower within a long throw of it, no more damage than a throw can do.
    /// Not a weapon and never lethal, so it is not a PvP matter.
    /// </summary>
    private void RelayBonk(long sender, Core.GlobalPos position, Vector3 direction, string extra)
    {
        if (ThrowHits.Bonk.Parse(extra) is not { } bonk || bonk.Victim == sender || bonk.Damage > ThrowHits.MaxDamage + 0.5f) return;
        if (!direction.IsFinite() || direction.Length() > 45f) return;
        var thrower = GetNodeOrNull<FootPlayer>("../Players/" + sender);
        var victim = GetNodeOrNull<FootPlayer>("../Players/" + bonk.Victim);
        if (thrower == null || victim == null || victim.Down != 0) return;
        const float Slack = 8f;
        // in LV95, from what the players published (#185)
        if (!(victim.Global.DistanceTo(position) <= Slack) || !(thrower.Global.DistanceTo(position) <= 60f)) return;
        GD.Print(FormattableString.Invariant($"[bonk] peer {sender} hit peer {bonk.Victim} with {bonk.Item} for {bonk.Damage:F1}"));
        var (bx, by, bz) = position.ToWire();
        var interest = GetNodeOrNull<Net.InterestService>("../" + Net.InterestService.NodeName);
        foreach (int peer in Multiplayer.GetPeers())
            if (peer != sender && (peer == bonk.Victim || interest?.ServerSees(peer, sender) != false || interest?.ServerSees(peer, bonk.Victim) != false))
                RpcId(peer, MethodName.Deliver, sender, (int)ItemEventKind.Bonk, bx, by, bz, direction, extra);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Deliver(long sender, int kind, double x, double y, double z, Vector3 direction, string extra)
    {
        var position = _origin.ToWorld(Core.GlobalPos.FromWire(x, y, z));
        direction = _origin.WorldOfEnu(position, direction);   // from the local east-up-south (#1503)
        // on the owner's body as this peer shows it, when it is here
        if (kind is not ((int)ItemEventKind.Hit or (int)ItemEventKind.Bonk) && GetNodeOrNull<FootPlayer>("../Players/" + Net.PlayerReplication.NodeName(sender)) is { } body && direction.LengthSquared() > 1e-6f)
            position = MuzzleOf(body, direction.Normalized(), kind != (int)ItemEventKind.Shot ? 0.1f
                : int.TryParse(extra, out int gun) ? Fass90.Of((ItemId)gun)?.MuzzleReach ?? 0.55f : 0.55f);   // a Fass 90's muzzle is further out (#2489)
        GD.Print(FormattableString.Invariant($"[items] event {(ItemEventKind)kind} from peer {sender} at {position.X:F1},{position.Y:F1},{position.Z:F1}"));
        Run(new ItemEvent(sender, (ItemEventKind)kind, position, direction, extra, Local: false));
    }

    private void Run(ItemEvent e)
    {
        if (_server) return;
        if (Handlers.TryGetValue(e.Kind, out var handler))
        {
            try { handler(this, e); }
            catch (Exception ex) { GD.PushError($"[items] {e.Kind} handler: {ex.Message}"); }
        }
        Received?.Invoke(e);
    }

    // ---- built-in effects ----------------------------------------------------------------------

    private void ShotEffect(ItemEvent e)
    {
        // which gun: extra is its item id; empty is the shotgun (the only gun before #178)
        var weapon = int.TryParse(e.Extra, out int id) ? Weapons.Get((ItemId)id) : null;
        bool pump = weapon == null || weapon.Id == ItemId.Shotgun;
        var (stream, pitch, db) = SfxSynth.Shotgun.Pick(_rng);
        Sound3D(e.Position, stream, pitch * (weapon?.Pitch ?? 1f), db - (pump ? 1f : 3f), unitSize: 18f, maxDistance: 1500f);
        LightPulse(e.Position, new Color(1f, 0.78f, 0.45f), energy: 2.5f, range: 3f, time: 0.05f);
        if (!e.Local) Glow(e.Position, new Color(1f, 0.85f, 0.5f), size: 0.25f, time: 0.04f);   // in the owner's own view it is a hard-edged square on the lens

        // the shooter racks the next shell: its body rocks back now, the slide handle and its clack
        // follow one cycle later. The owner's own viewmodel was already driven by ItemController.
        var shooter = e.Local
            ? GetViewport().GetCamera3D()?.GetParent() as Player.FootPlayer
            : GetNodeOrNull<Player.FootPlayer>("../Players/" + Net.PlayerReplication.NodeName(e.Peer));
        if (shooter != null)
        {
            shooter.BodyJolt();
            if (!e.Local && pump) shooter.GetNodeOrNull<HeldItemVisual>("HeldItem")?.Pump();
        }
        if (!pump) return;
        var at = e.Position;
        GetTree().CreateTimer(HeldItemVisual.PumpDelay + 0.10f).Timeout += () =>
        {
            if (!IsInsideTree()) return;
            var (stream, pitch, db) = SfxSynth.Pump.Pick(_rng);
            Sound3D(shooter != null && IsInstanceValid(shooter) ? shooter.GlobalPosition + Vector3.Up * 1.3f : at,
                stream, pitch, db - 4f, unitSize: 6f, maxDistance: 250f);
        };
    }

    /// <summary>A red flare climbing about 140 m over four seconds, a light on it, a pop and a hiss.</summary>
    private void FlareEffect(ItemEvent e)
    {
        Sound3D(e.Position, SfxSynth.Shotgun.Pick(_rng).Stream, 1.9f, -6f, unitSize: 12f, maxDistance: 1500f);
        var flare = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.6f, Height = 1.2f, RadialSegments = 8, Rings = 4 },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.25f, 0.15f),
            },
            TopLevel = true,
        };
        flare.AddChild(new OmniLight3D { LightColor = new Color(1f, 0.3f, 0.2f), LightEnergy = 8f, OmniRange = 60f, ShadowEnabled = false });
        AddChild(flare);
        flare.GlobalPosition = e.Position;
        var t = flare.CreateTween();
        t.TweenProperty(flare, "global_position", e.Position + Vector3.Up * 140f, 4.0).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);
        t.TweenInterval(2.0);
        t.TweenCallback(Callable.From(flare.QueueFree));
    }

    private void FlashEffect(ItemEvent e)
    {
        // the owner has its own full-screen flash; a light pulse right in front of its eyes would
        // only wash out the photo that is being taken
        LightPulse(e.Position + e.Direction * 0.15f, Colors.White, energy: 10f, range: 9f, time: 0.1f);
        if (!e.Local) Glow(e.Position, Colors.White, size: 0.2f, time: 0.08f);
        if (!e.Local) Sound3D(e.Position, SfxSynth.Tick, 0.6f, -6f, unitSize: 4f, maxDistance: 60f);
    }

    /// <summary>A positional one-shot on the Sfx bus, freed when it ends.</summary>
    public void Sound3D(Vector3 at, AudioStream stream, float pitch, float db, float unitSize = 10f, float maxDistance = 500f)
    {
        var s = new AudioStreamPlayer3D
        {
            Stream = stream, PitchScale = pitch, VolumeDb = db, UnitSize = unitSize, MaxDistance = maxDistance,
            Bus = SfxBus.Name, TopLevel = true,
        };
        AddChild(s);
        s.GlobalPosition = at;
        s.Finished += s.QueueFree;
        s.Play();
    }

    /// <summary>An omni light that fades to nothing over <paramref name="time"/> seconds, then goes.</summary>
    public void LightPulse(Vector3 at, Color color, float energy, float range, float time)
    {
        var light = new OmniLight3D
        {
            LightColor = color, LightEnergy = energy, OmniRange = range, ShadowEnabled = false, TopLevel = true,
        };
        AddChild(light);
        light.GlobalPosition = at;
        var t = light.CreateTween();
        t.TweenProperty(light, "light_energy", 0f, time).SetEase(Tween.EaseType.In);
        t.TweenCallback(Callable.From(light.QueueFree));
    }

    /// <summary>A small unshaded additive billboard, gone after <paramref name="time"/> seconds.</summary>
    public void Glow(Vector3 at, Color color, float size, float time)
    {
        var quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(size, size) },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = color,
                NoDepthTest = false,
            },
            TopLevel = true,
        };
        AddChild(quad);
        quad.GlobalPosition = at;
        var t = quad.CreateTween();
        t.TweenInterval(time);
        t.TweenCallback(Callable.From(quad.QueueFree));
    }
}
