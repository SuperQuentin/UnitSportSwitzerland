using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// Every radio lying in the world, at <c>World/Radios</c> on the server and on every client alike
/// (RPCs and the spawner route by node path), spawned through <c>World/RadioSpawner</c>. The
/// <c>VehicleManager</c> pattern: offline it adds and frees <see cref="RadioBody"/> nodes; online a
/// client asks and the server decides — a throw spawns it for everyone with the thrower as the
/// authority over its fall, a pick-up removes it for everyone and only one player can win it, and
/// play/stop set the state the server's synchronizer then carries to all.
///
/// <para>
/// A radio in a player's hand is not a node here: it is <c>FootPlayer.HeldRadio</c>, which the
/// holder writes and the player's own synchronizer carries. This manager hangs a
/// <see cref="RadioSpeaker"/> on every player holding a playing radio (<see cref="UpdateHeld"/>).
/// </para>
/// </summary>
public partial class RadioManager : Node3D, Core.IOriginContainer
{
    public const string NodeName = "Radios";

    /// <summary>How close a player must be to a playing radio to dance to it.</summary>
    public const float DanceRadius = 20f;

    /// <summary>How close to a radio to open it or pick it up.</summary>
    public const float Reach = 2.5f;

    /// <summary>A radio this far from every player, for this long, is cleared.</summary>
    private const float LonelyDistance = 3000f;
    private const double LonelyTime = 600;

    public static RadioManager? Instance { get; private set; }

    /// <summary>Where the players are, for despawning what nobody is near.</summary>
    public Func<IEnumerable<Vector3>>? PlayerPositions { get; set; }

    /// <summary>Client: every player body on this machine, local and remote, for held radios.</summary>
    public Func<IEnumerable<FootPlayer>>? Players { get; set; }

    /// <summary>The node name of the speaker a held radio hangs on its holder.</summary>
    public const string HeldSpeakerName = "HeldRadio";

    /// <summary>Client: the server refused something, with a line for the player.</summary>
    public static event Action<string>? Refused;
    /// <summary>Drops the subscribers a world left behind when it was freed (<see cref="Core.WorldStatics"/>).</summary>
    internal static void ResetEvents() => Refused = null;

    private MultiplayerSpawner? _spawner;
    private int _counter;
    private Action? _pendingPickUp;
    private readonly HashSet<string> _claimed = new();
    private double _housekeeping;

    /// <summary>This peer's origin: radio states carry LV95 (#185), the radios stand in world space.</summary>
    public Core.WorldOrigin Origin { get; private set; } = null!;

    public static RadioManager Create(Node world, Core.WorldOrigin origin)
    {
        var manager = new RadioManager { Name = NodeName, Origin = origin };
        world.AddChild(manager);
        manager._spawner = new MultiplayerSpawner
        {
            Name = "RadioSpawner",
            SpawnPath = new NodePath("../" + NodeName),
            SpawnFunction = Callable.From((Variant data) => (Node)RadioBody.Create(RadioState.FromDict(data.AsGodotDictionary()), origin)),
        };
        world.AddChild(manager._spawner);
        Instance = manager;
        return manager;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    private bool Online => NetLink.Online(this);

    // ---- client API ----------------------------------------------------------------------------

    /// <summary>Throws a radio into the world from where the player stands.</summary>
    public void Throw(RadioState state)
    {
        if (!Online)
        {
            AddChild(RadioBody.Create(state with { Owner = 0, Name = "" }, Origin));
            return;
        }
        RpcId(1, MethodName.RequestThrow, state.ToDict());
    }

    /// <summary>Asks to take a radio back. <paramref name="granted"/> runs if nobody was quicker.</summary>
    public void PickUp(RadioBody radio, Action granted)
    {
        if (!Online)
        {
            radio.QueueFree();
            granted();
            return;
        }
        _pendingPickUp = granted;
        RpcId(1, MethodName.RequestPickUp, radio.Name);
    }

    /// <summary>
    /// Puts a CD in and starts it, from the beginning, for everyone. <paramref name="length"/> is
    /// only trusted for a personal CD (id &lt; 0), which the server has never seen.
    /// </summary>
    public void Play(RadioBody radio, int cdId, float length)
    {
        if (!Online) { StartOn(radio, cdId, length); return; }
        RpcId(1, MethodName.RequestPlay, radio.Name, cdId, length);
    }

    /// <summary>Moves a world radio's song to <paramref name="at"/> seconds in (#734), for everyone: a new start on the clock.</summary>
    public void Seek(RadioBody radio, double at)
    {
        if (!Online) { SeekOn(radio, at); return; }
        RpcId(1, MethodName.RequestSeek, radio.Name, at);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestSeek(string name, double at)
    {
        if (!Multiplayer.IsServer()) return;
        if (GetNodeOrNull<RadioBody>(name) is { } radio) SeekOn(radio, at);
    }

    private static void SeekOn(RadioBody radio, double at)
    {
        if (!radio.Playing || radio.Length <= 0 || !double.IsFinite(at)) return;
        radio.StartedAt = ClockSync.ServerNow - Math.Clamp(at, 0, radio.Length - 0.5);
    }

    /// <summary>Turns a world radio's own volume (#734), for everyone.</summary>
    public void SetVolume(RadioBody radio, float volume)
    {
        volume = RadioLoudness.Clamp(volume);
        if (!Online) { radio.Volume = volume; return; }
        RpcId(1, MethodName.RequestVolume, radio.Name, volume);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestVolume(string name, float volume)
    {
        if (!Multiplayer.IsServer()) return;
        if (GetNodeOrNull<RadioBody>(name) is { } radio) radio.Volume = RadioLoudness.Clamp(volume);
    }

    /// <summary>
    /// Sets a world radio's voice/music mix (#1153), for everyone. Its owner's (the player who threw
    /// it; anyone's when it has none): the server checks.
    /// </summary>
    public void SetMix(RadioBody radio, Vector2 mix)
    {
        mix = mix.Clamp(Vector2.Zero, Vector2.One);
        if (!Online) { radio.Mix = mix; return; }
        RpcId(1, MethodName.RequestMix, radio.Name, mix);
    }

    /// <summary>Whether <paramref name="peer"/> may set <paramref name="radio"/>'s mix: its owner, or anyone for a radio nobody owns.</summary>
    public static bool MayMix(RadioBody radio, long peer) => radio.Owner <= 0 || radio.Owner == peer;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestMix(string name, Vector2 mix)
    {
        if (!Multiplayer.IsServer()) return;
        if (GetNodeOrNull<RadioBody>(name) is { } radio && MayMix(radio, Multiplayer.GetRemoteSenderId()))
            radio.Mix = mix.Clamp(Vector2.Zero, Vector2.One);
    }

    public void Stop(RadioBody radio)
    {
        if (!Online) { radio.Playing = false; return; }
        RpcId(1, MethodName.RequestStop, radio.Name);
    }

    /// <summary>The nearest radio within reach of a point, or null.</summary>
    public RadioBody? Nearest(Vector3 point, float reach)
    {
        RadioBody? best = null;
        float bestDist = reach;
        foreach (var node in GetChildren())
            if (node is RadioBody r && !_claimed.Contains(r.Name))
            {
                float d = r.GlobalPosition.DistanceTo(point);
                if (d < bestDist) { bestDist = d; best = r; }
            }
        return best;
    }

    /// <summary>The nearest radio that is playing within <paramref name="radius"/>, or null — the one to dance to.</summary>
    public RadioBody? NearestPlaying(Vector3 point, float radius)
    {
        RadioBody? best = null;
        float bestDist = radius;
        foreach (var node in GetChildren())
            if (node is RadioBody { Playing: true } r && r.Cd != null && r.WantedPosition < r.Length)
            {
                float d = r.GlobalPosition.DistanceTo(point);
                if (d < bestDist) { bestDist = d; best = r; }
            }
        return best;
    }

    /// <summary>Music to dance to: where it plays (a radio lying there, or the player carrying one), which CD, since when.</summary>
    public readonly record struct Music(Node3D Source, int CdId, double StartedAt)
    {
        public bool BeatAt(double now, out float phase, out int beat, out int bar, out MusicStyle style) =>
            RadioBody.BeatOf(CdId, StartedAt, now, out phase, out beat, out bar, out style);

        /// <summary>
        /// The shared clock as this listener hears this music (#2501): a concert's PA is late by its distance, so a body dances on
        /// the clock less that delay (<see cref="Concert.ConcertMusic.HeardDelay"/>), as the pogo judge does; a radio is heard on time.
        /// </summary>
        public double Now(double serverNow) =>
            Source.GetParent() is Concert.ConcertMusic pa ? Avatar.HeardClock.Time(serverNow, pa.HeardDelay) : serverNow;

        /// <summary>The CD's section at a bar, for picking dance moves (#728, <see cref="RadioBody.SectionOfBar"/>).</summary>
        public Avatar.DanceSlotMusic SectionOfBar(int bar, int slotStart, out int sectionStart) =>
            RadioBody.SectionOfBar(CdId, bar, slotStart, out sectionStart);
    }

    /// <summary>
    /// The nearest music within <paramref name="radius"/> (#261): a playing radio in the world, or a
    /// player carrying one that plays, in the hand or on the back. Null when none, or when the CD
    /// is unknown here (nothing to take the beat from). With <paramref name="heard"/>, only music
    /// this machine's speaker actually plays: a radio "on" with a CD it cannot load (someone
    /// else's personal CD, a failed fetch) is silent, and must not offer a dance.
    /// </summary>
    public Music? NearestMusic(Vector3 point, float radius, bool heard = false)
    {
        if (heard && !MusicAudible()) return null;
        Music? best = null;
        float bestDist = radius;
        if (NearestPlaying(point, radius) is { } radio && (!heard || radio.Speaker is { Playing: true }))
        {
            best = new Music(radio, radio.CdId, radio.StartedAt);
            bestDist = radio.GlobalPosition.DistanceTo(point);
        }
        // the church radio (#370), inside the church this player is in
        if (Interiors.ChurchRadios.Instance?.Music(point, bestDist) is { } church
            && (!heard || church.Source is RadioSpeaker { Playing: true }))
        {
            best = church;
            bestDist = church.Source.GlobalPosition.DistanceTo(point);
        }
        // the furry convention's ballroom (#2342): the rat beat of its parties and contest turns, inside that room
        if (Occasions.Festivals.Furcon.FurconStage.Instance?.Music(point, bestDist) is { } furcon
            && (!heard || furcon.Source is RadioSpeaker { Playing: true }))
        {
            best = furcon;
            bestDist = furcon.Source.GlobalPosition.DistanceTo(point);
        }
        // a stadium's concert (#885): the whole bowl dances to it
        if (best == null && Concert.ConcertRig.MusicNear(point) is { } concert
            && (!heard || concert.Source is RadioSpeaker { Playing: true }))
            best = concert;
        if (Players == null) return best;
        double now = ClockSync.ServerNow;
        foreach (var p in Players())
        {
            if (!IsInstanceValid(p) || !p.IsInsideTree() || RadioPlay.Decode(p.HeldRadio) is not { } play || !play.Sounding(now)) continue;
            if (CdLibrary.Instance?.Find(play.CdId) == null) continue;
            if (heard && p.GetNodeOrNull<RadioSpeaker>(HeldSpeakerName) is not { Playing: true }) continue;
            float d = p.GlobalPosition.DistanceTo(point);
            if (d < bestDist) { bestDist = d; best = new Music(p, play.CdId, play.StartedAt); }
        }
        return best;
    }

    /// <summary>
    /// Whether music can reach this machine's speakers at all: false when the Music bus, or any
    /// bus it feeds into (Master), is muted — the Music or Master slider at 0 mutes them
    /// (<see cref="Audio.SfxBus.ApplyVolumes"/>).
    /// </summary>
    private static bool MusicAudible()
    {
        int bus = AudioServer.GetBusIndex(Audio.SfxBus.Music);
        for (int hops = 0; bus >= 0 && hops < 16; hops++)
        {
            if (AudioServer.IsBusMute(bus) || AudioServer.GetBusVolumeDb(bus) <= -79f) return false;
            if (bus == 0) return true;
            bus = AudioServer.GetBusIndex(AudioServer.GetBusSend(bus));
        }
        return true;
    }

    // ---- object containers (#689) --------------------------------------------------------------

    /// <summary>Server: true for a radio the object containers keep (asleep far from everyone, never cleared as lonely).</summary>
    public Func<RadioBody, bool>? Keeps { get; set; }

    /// <summary>Server: a radio is about to leave the world for good (picked up): the containers write that down first.</summary>
    public Action<RadioBody>? Removing { get; set; }

    /// <summary>A pick-up is in flight for this radio: it must not be put to sleep under the picker.</summary>
    public bool IsClaimedOnServer(string name) => _claimed.Contains(name);

    private void Spawn(RadioState state, bool keepOid = false)
    {
        if (!keepOid || state.Oid == 0) state = state with { Oid = Vehicles.VehicleState.NewOid() };
        _spawner!.Spawn(state.ToDict());
    }

    /// <summary>
    /// Server: brings a radio back from a container (#689): standing where it was, silent (nobody
    /// was there to hear it, and the shared clock it played by is not this run's), the server its
    /// authority, its oid kept; under its own name unless something holds it now.
    /// </summary>
    public string? Restore(RadioState state)
    {
        if (!Multiplayer.IsServer() || _spawner == null) return null;
        string name = state.Name;
        if (string.IsNullOrEmpty(name) || HasNode(name)) name = $"radio_r_{++_counter}";
        Spawn(state with { Owner = 0, Name = name, Settled = true, Velocity = Vector3.Zero, Playing = false, StartedAt = 0 }, keepOid: true);
        return name;
    }

    // ---- server side ---------------------------------------------------------------------------

    private static void StartOn(RadioBody radio, int cdId, float length)
    {
        radio.CdId = cdId;
        radio.StartedAt = ClockSync.ServerNow;
        radio.Length = length;
        radio.Playing = true;
    }

    /// <summary>
    /// How long a CD lasts, as far as this side can trust it: the library's word for a shared CD,
    /// the player's (bounded) for a personal one; negative when the CD cannot be played here.
    /// </summary>
    internal static float TrustedLength(int cdId, float claimed)
    {
        if (cdId > 0) return CdLibrary.Instance?.All.GetValueOrDefault(cdId) is { } cd ? cd.Duration : -1f;
        if (cdId < 0 && float.IsFinite(claimed) && claimed > 0) return Math.Min(claimed, CdBurner.MaxSeconds + 1);
        return -1f;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestThrow(Godot.Collections.Dictionary data)
    {
        if (!Multiplayer.IsServer() || _spawner == null) return;
        long sender = Multiplayer.GetRemoteSenderId();
        var thrown = RadioState.FromDict(data);
        // a full-strength throw (ThrowAim.MaxSpeed) from a sprint, with room to spare
        if (thrown.Velocity.Length() > 40f || !thrown.Position.IsFinite)
        {
            RpcId(sender, MethodName.ThrowRefused);
            return;
        }
        // the CD it was playing in the hand carries on, if the server can vouch for it
        float length = thrown.Playing ? TrustedLength(thrown.CdId, thrown.Length) : -1f;
        var state = thrown with
        {
            Owner = sender, Name = $"radio_{sender}_{++_counter}", Settled = false,
            Playing = length > 0 && double.IsFinite(thrown.StartedAt) && thrown.StartedAt <= ClockSync.ServerNow + 1,
            Length = Math.Max(length, 0),
        };
        Spawn(state);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestPickUp(string name)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (GetNodeOrNull<RadioBody>(name) is not { } radio || !_claimed.Add(name))
        {
            RpcId(sender, MethodName.PickUpRefused);
            return;
        }
        // off the containers' book before anyone has it (#689): a crash now must not bring it back
        Removing?.Invoke(radio);
        radio.QueueFree();   // the spawner removes it on every client
        _claimed.Remove(name);
        RpcId(sender, MethodName.PickUpGranted);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestPlay(string name, int cdId, float length)
    {
        if (!Multiplayer.IsServer()) return;
        if (GetNodeOrNull<RadioBody>(name) is not { } radio) return;
        length = TrustedLength(cdId, length);
        if (length <= 0) return;
        StartOn(radio, cdId, length);
        GD.Print($"[radio] {name} plays CD {cdId} from {radio.StartedAt:F2}");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStop(string name)
    {
        if (!Multiplayer.IsServer()) return;
        if (GetNodeOrNull<RadioBody>(name) is { } radio) radio.Playing = false;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void PickUpGranted()
    {
        var granted = _pendingPickUp;
        _pendingPickUp = null;
        granted?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void PickUpRefused()
    {
        _pendingPickUp = null;
        Refused?.Invoke("Someone else picked that radio up first.");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ThrowRefused() => Refused?.Invoke("The server refused that throw; the radio is back in your pocket.");

    /// <summary>
    /// Server: a player left, and nobody simulates their radios any more. They are put back
    /// where they were last seen, standing, with the server as their authority.
    /// </summary>
    public void ForgetOwner(long peer)
    {
        if (_spawner == null) return;
        var respawn = new List<RadioState>();
        foreach (var node in GetChildren())
            if (node is RadioBody r && r.Owner == peer)
            {
                respawn.Add(r.Capture() with { Owner = 0, Name = $"radio_srv_{++_counter}", Settled = true });
                r.QueueFree();
            }
        // the same radio (its oid kept): the containers follow it to its new name
        foreach (var state in respawn) Spawn(state, keepOid: true);
    }

    /// <summary>
    /// Ends a CD when it has run out, and clears radios nobody has been near for a long time.
    /// Done by whoever owns the list: the server online, the client offline.
    /// </summary>
    public override void _Process(double delta)
    {
        if (!NetworkManager.DedicatedServer && DisplayServer.GetName() != "headless")
        {
            UpdateHeld();
            // things near the music move with it (#734): drawn only, never physics
            BeatField.Step(this, GetViewport()?.GetCamera3D()?.GlobalPosition, ClockSync.ServerNow);
        }
        if (!NetLink.IsServer(this)) return;   // a client, or the link is down (#211)
        _housekeeping += delta;
        if (_housekeeping < 1) return;
        double step = _housekeeping;
        _housekeeping = 0;

        var players = PlayerPositions?.Invoke().ToList() ?? new List<Vector3>();
        foreach (var node in GetChildren())
        {
            if (node is not RadioBody r) continue;
            if (r.Playing && r.WantedPosition >= r.Length) Ended(r);
            // the object containers put it to sleep instead (#689)
            if (Keeps?.Invoke(r) == true) { r.LonelyFor = 0; continue; }
            bool near = players.Count == 0 || players.Any(p => p.DistanceTo(r.GlobalPosition) < LonelyDistance);
            r.LonelyFor = near ? 0 : r.LonelyFor + step;
            if (r.LonelyFor > LonelyTime) r.QueueFree();
        }
    }

    /// <summary>
    /// Client: a speaker on every player carrying a radio that plays — in the hand or on the back
    /// (#261) — none on anyone else. The carrier's own copy too: they hear their radio like everyone near them.
    /// </summary>
    private void UpdateHeld()
    {
        if (Players == null) return;
        foreach (var player in Players())
        {
            if (!IsInstanceValid(player)) continue;
            var speaker = player.GetNodeOrNull<RadioSpeaker>(HeldSpeakerName);
            var play = RadioPlay.Decode(player.HeldRadio);
            if (play is not { } p)
            {
                if (speaker != null) speaker.On = false;   // kept, silent: cheaper than a node per switch
                continue;
            }
            if (speaker == null)
            {
                speaker = new RadioSpeaker { Name = HeldSpeakerName, Position = new Vector3(0, 1.15f, 0) };
                player.AddChild(speaker);
            }
            speaker.CdId = p.CdId;
            speaker.StartedAt = p.StartedAt;
            speaker.Length = p.Length;
            speaker.Volume = player.RadioVolume;
            speaker.Voice = player.RadioMix.X;
            speaker.Music = player.RadioMix.Y;
            speaker.On = true;
        }
    }
}
