using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Concert.Protocols;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>What an operator's cue does to the desk on every peer.</summary>
public enum CueKind : byte { Go = 0, Section = 1, Bpm = 2, Blackout = 3, Master = 4, Fx = 5, Camera = 6, Voice = 7, Music = 8, Emoji = 9, Motion = 10 }

/// <summary>
/// Hosting a set and running it live (#885), at <c>World/Concerts</c> on the server and every client.
///
/// <para>
/// <b>Hosting</b>: a player who may (an admin; offline, the player) takes a stadium's show with
/// <c>/concert host [seed]</c> or the OSC <c>/concert/host</c>: the server records the seed and the
/// operator and tells every peer (and every late joiner), so everyone builds that stage and rig in
/// place of tonight's. <c>/concert release</c>, or the operator leaving, gives tonight's back.
/// </para>
///
/// <para>
/// <b>Running it</b>: the operator's game listens to Chataigne, TouchDesigner or a console
/// (<see cref="ShowInput"/>: Art-Net, sACN, OSC, turned on with <c>/concert input …</c>). Universes it
/// receives play on its own rig at once and go to the server, at most 30 times a second each,
/// unreliable-ordered on their own channel; the server takes them only from the operator and relays
/// them to the players within <see cref="RelayRange"/> of the stadium, whose rigs play them in place of
/// the desk (<see cref="ConcertRig.TakeUniverse"/>; the desk comes back two seconds after the last
/// frame). OSC cues (go, section, bpm, blackout, master) drive the desk instead when no DMX streams:
/// reliable, kept by the server for late joiners, stamped with the shared clock so the beat is the
/// same everywhere. <c>/concert patch</c> writes the rig's patch for the controller.
/// </para>
/// </summary>
public partial class ConcertService : Node
{
    public const string NodeName = "Concerts";
    /// <summary>The DMX stream's own ENet channel: 2 is the tiles', 3 the web radio's.</summary>
    public const int Channel = 4;
    /// <summary>Players this far from a stadium get its DMX, m.</summary>
    public const double RelayRange = 1500;
    /// <summary>A universe goes to the server at most this often, Hz.</summary>
    public const float SendRate = 30f;

    public static ConcertService? Instance { get; private set; }

    private bool _server;

    /// <summary>Server: the chat, to answer a request with a line (wired by ServerWorld).</summary>
    public ChatManager? Chat { get; set; }
    /// <summary>Client: this screen's player, whose stadium the operator's commands are about.</summary>
    public Func<FootPlayer?>? Local { get; set; }
    /// <summary>The seed each stadium's rig was last built for here (null: tonight's).</summary>
    private readonly Dictionary<int, int?> _built = new();

    /// <summary>A stadium's hosted set: its seed, its operator; and the cues in force.</summary>
    private sealed class Hosted
    {
        public int Seed = -1;
        public long Operator;
        public int Held = -1;
        public bool Blackout;
        public float Master = 1f, Bpm;
        /// <summary>The PA's voice/music mix (#1153), 0..1 each.</summary>
        public float Voice = 1f, Music = 1f;
        /// <summary>How many lyric emoji, over the crowd and on the screens (#2552), 0..1.</summary>
        public float Emoji = 1f;
        public int Camera = -1;
        /// <summary>The parts of the CDs' tracked performances the show uses.</summary>
        public MotionUse Motion;
        /// <summary>Server: the screens' effect pick (#2597), for late joiners.</summary>
        public int ScreenFx;
        public double BpmAt;
    }

    private readonly Dictionary<int, Hosted> _hosted = new();

    /// <summary>
    /// The rig imported on a hosted set (#941), packed as it travels and unpacked once: the server's
    /// (checked when the operator sends it), mirrored on every client, dropped with the set.
    /// </summary>
    private readonly Dictionary<int, (byte[] Packed, Mvr.RigData Rig)> _rigs = new();

    /// <summary>The imported rig of a stadium's hosted set, or null for the generated one.</summary>
    public Mvr.RigData? RigFor(int stadium) => _rigs.TryGetValue(stadium, out var r) ? r.Rig : null;
    /// <summary>Who operates which camera, by stadium and camera: the server's, mirrored on every client.</summary>
    private readonly Dictionary<(int Stadium, int Cam), long> _crew = new();

    /// <summary>Universes received from the server so far (a check reads it).</summary>
    public long FramesReceived { get; private set; }
    public byte[]? LastFrame { get; private set; }

    /// <summary>The operator's input, once turned on.</summary>
    public ShowInput? Input { get; private set; }
    private readonly Dictionary<int, double> _sentAt = new();

    public static ConcertService Create(Node world, bool server)
    {
        var s = new ConcertService { Name = NodeName, _server = server };
        world.AddChild(s);
        Instance = s;
        return s;
    }

    public override void _ExitTree()
    {
        Input?.Dispose();
        if (_cds != null) Unfollow(_cds);
        ConcertMvrTool.Xchange(new[] { "off" }, null);
        if (Instance == this) Instance = null;
    }

    private bool Online => NetLink.Online(this);

    // ---- what the director asks -------------------------------------------------------------------

    /// <summary>The seed hosted at a stadium, or null for tonight's.</summary>
    public int? SeedFor(int stadium) => _hosted.TryGetValue(stadium, out var h) && h.Seed >= 0 ? h.Seed : null;

    /// <summary>What plays at a venue today, for <c>/stadium</c> (#994): a hosted set, or tonight's show and its hours.</summary>
    public static string ShowAt(StadiumSpec venue)
    {
        if (Instance?.SeedFor(Array.IndexOf(StadiumCatalog.All, venue)) is { } seed)
            return $"set {seed} hosted now, {ConcertPlanner.Plan(venue, seed).Artist}";
        if (!ConcertPlanner.Open(venue, Core.Calendar.Now.Date)) return $"no stage today, it stands only in its season ({venue.Season})";
        var e = ConcertPlanner.Tonight(venue, Core.Calendar.Now.Date);
        static string Clock(float hour) => $"{(int)hour:00}:{(int)Math.Round(hour % 1 * 60):00}";
        return $"tonight {Clock(e.StartHour)}-{Clock(e.EndHour)}, {e.Artist} ({e.Genre})";
    }

    /// <summary>
    /// <c>/concert join</c> (#1173): the venues with a set hosted now, nearest <paramref name="at"/> first
    /// (catalog order without a position); empty when nobody hosts.
    /// </summary>
    public List<StadiumSpec> HostedVenues(GlobalPos? at)
    {
        var venues = _hosted.Where(kv => kv.Value.Seed >= 0 && kv.Key >= 0 && kv.Key < StadiumCatalog.All.Length)
            .OrderBy(kv => kv.Key).Select(kv => StadiumCatalog.All[kv.Key]);
        return at is { } p ? [.. venues.OrderBy(v => p.HorizontalDistanceTo(v.Centre))] : [.. venues];
    }

    /// <summary>The cues in force at a stadium, if a set is hosted there.</summary>
    public (int Held, bool Blackout, float Master)? CuesOf(int stadium) =>
        _hosted.TryGetValue(stadium, out var h) ? (h.Held, h.Blackout, h.Master) : null;

    /// <summary>The emoji level held at a stadium (#2552), if a set is hosted there.</summary>
    public float? EmojiOf(int stadium) => _hosted.TryGetValue(stadium, out var h) ? h.Emoji : null;

    /// <summary>The tracked parts a stadium's show uses; none without a hosted set.</summary>
    public MotionUse MotionOf(int stadium) => _hosted.TryGetValue(stadium, out var h) ? h.Motion : MotionUse.None;

    /// <summary>Turns tracked parts on or off, as a cue of the desk: its operator's.</summary>
    public void AskMotion(int stadium, MotionUse part, bool on) => SendCue(stadium, CueKind.Motion, MotionCue(part, on), ClockSync.ServerNow % 86400.0);

    /// <summary>The cue's value: the parts, negative to turn them off.</summary>
    private static float MotionCue(MotionUse part, bool on) => on ? (int)part : -(int)part;

    public long OperatorOf(int stadium) => _hosted.TryGetValue(stadium, out var h) ? h.Operator : 0;

    /// <summary>The cues in force, put on a rig as it is built (a tile loaded after they came).</summary>
    public void ApplyCues(int stadium, ConcertRig rig)
    {
        rig.Music.Held = SetOf(stadium);
        rig.ScreenPick = _screenPick.GetValueOrDefault(stadium);
        if (!_hosted.TryGetValue(stadium, out var h)) return;
        var d = rig.Desk;
        d.HeldSection = h.Held >= 0 ? (ShowSection)h.Held : null;
        d.Blackout = h.Blackout;
        d.Master = h.Master;
        d.Camera = h.Camera;
        rig.Music.Mix = new Vector2(h.Voice, h.Music);
        rig.EmojiLevel = h.Emoji;
        if (h.Bpm > 0) d.SetTempo(h.Bpm, h.BpmAt % 86400.0);
    }

    private static ConcertRig? RigOf(int stadium) =>
        stadium >= 0 && stadium < StadiumCatalog.All.Length && ConcertRig.Live.TryGetValue(StadiumCatalog.All[stadium].Name, out var r) ? r : null;

    /// <summary>The stadium nearest a player, the one its commands are about.</summary>
    public static int StadiumNear(GlobalPos at)
    {
        int best = 0;
        double bestD = double.MaxValue;
        for (int i = 0; i < StadiumCatalog.All.Length; i++)
        {
            var s = StadiumCatalog.All[i];
            double d = at.HorizontalDistanceTo(s.Centre);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private long Me => Online ? Multiplayer.GetUniqueId() : 1;
    public bool IsOperator(int stadium) => !Online || OperatorOf(stadium) == Me;
    /// <summary>Whether <paramref name="peer"/> is this machine's player (the desk's camera cards say "you").</summary>
    public bool IsMe(long peer) => peer == Me;

    // ---- the server -------------------------------------------------------------------------------

    /// <summary>Server: <c>/concert host|release|status</c> from a player; returns the reply.</summary>
    public string Command(long sender, string rest, bool admin, GlobalPos? at)
    {
        var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int stadium = at is { } p ? StadiumNear(p) : 0;
        string name = StadiumCatalog.All[stadium].Name;
        switch (parts.Length == 0 ? "status" : parts[0].ToLowerInvariant())
        {
            case "host":
                // a word that is not a seed ("/concert host status") was a new random set every time (#994)
                if (parts.Length > 2 || (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)))
                    return $"'{string.Join(' ', parts[1..])}' is not a set number: /concert host [seed], no seed for a random set.";
                int seed = parts.Length == 2 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : Random.Shared.Next(1, 100000);
                return ServeHost(sender, stadium, seed, admin);
            case "release":
                return ServeRelease(sender, stadium, admin);
            case "song" or "songs":
                return ServeSong(sender, stadium, parts[1..], admin);
            case "cue":
                // the operator's cues by hand: what OSC and the desk screen send
                if (!_hosted.TryGetValue(stadium, out var hc) || hc.Seed < 0) return "Host a set first ('/concert host [seed]').";
                if (hc.Operator != sender) return "Only the show's operator cues it.";
                double when = ClockSync.ServerNow % 86400.0;
                string what = parts.Length > 1 ? parts[1] : "";
                float arg = parts.Length > 2 && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ? x : 1f;
                switch (what)
                {
                    case "go": ServeCue(stadium, (int)CueKind.Go, 0, when); return "GO.";
                    case "bpm": ServeCue(stadium, (int)CueKind.Bpm, arg, when); return $"Tempo {arg:F0}.";
                    case "blackout": ServeCue(stadium, (int)CueKind.Blackout, parts.Length > 2 ? arg : (hc.Blackout ? 0 : 1), when); return "Blackout.";
                    case "master": ServeCue(stadium, (int)CueKind.Master, arg, when); return $"Master {arg:F2}.";
                    // the PA's mix (#1153): the singer and the band, on CDs burnt with their stems
                    case "voice": ServeCue(stadium, (int)CueKind.Voice, arg, when); return $"Voice {arg:F2}.";
                    case "music": ServeCue(stadium, (int)CueKind.Music, arg, when); return $"Music {arg:F2}.";
                    // the emoji over the crowd and on the screens for what the words lean to (#2552)
                    case "emoji": ServeCue(stadium, (int)CueKind.Emoji, arg, when); return $"Lyric emoji {EmojiRules.Level(arg):F2}.";
                    // the CD's tracked performance (docs/notes/concert/tracked-performance.md), a part at a time
                    case "extend":
                    {
                        string how = parts.Length > 2 ? parts[2].ToLowerInvariant() : "";
                        if (how is not ("on" or "off")) return $"/concert cue extend on|off (now {((hc.Motion & MotionUse.Extend) != 0 ? "on" : "off")}).";
                        ServeCue(stadium, (int)CueKind.Motion, MotionCue(MotionUse.Extend, how == "on"), when);
                        return how == "on" ? "Gaps in the tracked dance: more of the performer's own moves." : "Gaps in the tracked dance: the game's own moves.";
                    }
                    case "dance" or "lips" or "stage":
                    {
                        var part = what == "dance" ? MotionUse.Dance : what == "lips" ? MotionUse.Lips : MotionUse.Stage;
                        string how = parts.Length > 2 ? parts[2].ToLowerInvariant() : "";
                        if (how is not ("tracked" or "default")) return $"/concert cue {what} tracked|default (now {((hc.Motion & part) != 0 ? "tracked" : "default")}).";
                        ServeCue(stadium, (int)CueKind.Motion, MotionCue(part, how == "tracked"), when);
                        return how == "default" ? $"The lead's {what}: the game's own."
                            : $"The lead's {what}: the tracked performance where the song has one{(PlayingCd(stadium) is { Motion: null } none ? $" (\"{none.Title}\" has none: '/concert track <link>')" : "")}.";
                    }
                    case "release": ServeCue(stadium, (int)CueKind.Section, -1, when); return "The song runs the sections again.";
                    case "fx":
                        // the screens' video effect (#2597), held until changed: it travels as a shot of an effect whose number is past the rig's groups
                        if (parts.Length >= 3 && parts[2].Equals("list", StringComparison.OrdinalIgnoreCase))
                            return "Screen effects: " + string.Join(", ", Enum.GetNames<ScreenEffect>().Skip(1)).ToLowerInvariant() + ", auto, off.";
                        if (parts.Length < 3 || ParseScreenFx(parts[2]) is not { } pick) return ScreenFxUsage;
                        ServeCue(stadium, (int)CueKind.Fx, ScreenFxCue + pick, when);
                        return pick == ScreenFx.PickAuto ? "Screen effects: the music picks them."
                            : pick == ScreenFx.PickOff ? "Screen effects off: the clean picture." : $"Screen effect held: {(ScreenEffect)(pick - 1)}.";
                    case "camera":
                        int cam = parts.Length > 2 && int.TryParse(parts[2], out int n) ? n - 1 : -1;
                        ServeCue(stadium, (int)CueKind.Camera, cam, when);
                        return cam < 0 ? "Cameras: the auto-director cuts." : $"On air: camera {cam + 1}, {ConcertCameras.Names[Math.Clamp(cam, 0, ConcertCameras.Names.Length - 1)]}.";
                    case "flames": ServeCue(stadium, (int)CueKind.Fx, (int)RigGroup.Flames, when); return "Flames!";
                    case "co2": ServeCue(stadium, (int)CueKind.Fx, (int)RigGroup.Co2, when); return "CO2!";
                    case "confetti": ServeCue(stadium, (int)CueKind.Fx, (int)RigGroup.Confetti, when); return "Confetti!";
                    case "gerbs": ServeCue(stadium, (int)CueKind.Fx, (int)RigGroup.Gerbs, when); return "Gerbs!";
                    case "pyro": ServeCue(stadium, (int)CueKind.Fx, (int)RigGroup.Airbursts, when); return "Airbursts!";
                    default:
                        if (Enum.TryParse<ShowSection>(what, true, out var sec)) { ServeCue(stadium, (int)CueKind.Section, (int)sec, when); return $"Held: {sec}."; }
                        return "/concert cue go | calm|groove|chorus|peak|blackout | release | bpm <n> | master <0..1> | voice <0..1> | music <0..1> | emoji <0..1> | dance|lips|stage tracked|default | flames|co2|confetti|gerbs|pyro | camera <1..12|auto> | fx <name|auto|off>";
                }
            case "track":
                return ServeTrack(sender, stadium, rest.TrimStart()["track".Length..].Trim(), admin);
            case "status":
                return _hosted.TryGetValue(stadium, out var h) && h.Seed >= 0
                    ? $"{name}: set {h.Seed} ({ConcertPlanner.Plan(StadiumCatalog.All[stadium], h.Seed).Artist}), operator {h.Operator}"
                    : $"{name}: tonight's show; '/concert host [seed]' takes it";
            default:
                return "/concert join | host [seed] | release | status | song [list | library | next | prev | <n | title> | seek | up | down | after | add | remove | shuffle | stop | play | pa | auto] | track [song] <link...> | track off|stop [song]; on your own game: /concert input artnet|sacn|osc on|off, /concert patch";
        }
    }

    private string ServeHost(long sender, int stadium, int seed, bool admin)
    {
        if (!admin) return "Hosting a concert is for admins ('/login').";
        if (_hosted.TryGetValue(stadium, out var h) && h.Operator != 0 && h.Operator != sender)
            return $"Someone else ({h.Operator}) runs that show; '/concert release' first.";
        _hosted[stadium] = new Hosted { Seed = seed, Operator = sender };
        SetRig(stadium, Array.Empty<byte>());   // a new set starts on its own rig
        SetSongs(stadium, null);                // and its own setlist from the top of the clock
        Announce(stadium);
        // hosted again with the same seed, nobody builds the stage anew: the last held screen effect is taken off by name
        ServeCue(stadium, (int)CueKind.Fx, ScreenFxCue + ScreenFx.PickAuto, ClockSync.ServerNow % 86400.0);
        var e = ConcertPlanner.Plan(StadiumCatalog.All[stadium], seed);
        return $"You host set {seed} at {e.Stadium.Name}: {e}";
    }

    private string ServeRelease(long sender, int stadium, bool admin)
    {
        if (!_hosted.TryGetValue(stadium, out var h) || h.Seed < 0) return "No set is hosted there.";
        if (h.Operator != sender && !admin) return "Only its operator or an admin can release it.";
        _hosted.Remove(stadium);
        SetRig(stadium, Array.Empty<byte>());
        SetSongs(stadium, null);
        Announce(stadium);
        return "Released: tonight's show is back.";
    }

    /// <summary>Server: a stadium's set and cues to every client.</summary>
    private void Announce(int stadium)
    {
        foreach (int peer in Peers()) SendState(peer, stadium);
        if (!Online) ApplyState(stadium);
    }

    /// <summary>A shot's number from here on is the screens' effect pick (<see cref="ScreenFx.PickAuto"/> and up), not a rig group: an older peer ignores it.</summary>
    private const int ScreenFxCue = 1000;
    private const string ScreenFxUsage = "/concert cue fx <name|auto|off>: kaleidoscope, mirror, tunnel, thermal, halftone, vhs, glitch, echo... ('/concert cue fx list' names them all)";
    /// <summary>This peer's copy of each stadium's pick: put on a rig built again.</summary>
    private readonly Dictionary<int, int> _screenPick = new();

    /// <summary>This peer's copy of the screens' effect pick at a stadium (<see cref="ScreenFx.PickAuto"/> when never cued).</summary>
    public int ScreenPickOf(int stadium) => _screenPick.GetValueOrDefault(stadium);

    private static int? ParseScreenFx(string word) => word.ToLowerInvariant() switch
    {
        "auto" => ScreenFx.PickAuto,
        "off" => ScreenFx.PickOff,
        _ => !char.IsDigit(word[0]) && Enum.TryParse<ScreenEffect>(word, true, out var e) && e != ScreenEffect.None ? ScreenFx.PickOf(e) : null,
    };

    private void SendState(long peer, int stadium)
    {
        var h = _hosted.GetValueOrDefault(stadium) ?? new Hosted();
        RpcId(peer, MethodName.State, stadium, h.Seed, h.Operator, h.Held, h.Blackout, h.Master, h.Bpm, h.BpmAt, h.Camera, new Vector3(h.Voice, h.Music, h.Emoji), (int)h.Motion);
    }

    /// <summary>Server: what a joining player must know (<c>ServerWorld.OnPeerAccepted</c>).</summary>
    public void SendTo(long peer)
    {
        // the rig before the set, so the joiner builds the stage once with it
        foreach (var (stadium, r) in _rigs) RpcId(peer, MethodName.RigSet, stadium, r.Packed);
        foreach (int stadium in _hosted.Keys) SendState(peer, stadium);
        // a late joiner gets the held screen effect too
        foreach (var (stadium, h) in _hosted)
            if (h.ScreenFx != ScreenFx.PickAuto) RpcId(peer, MethodName.Fired, stadium, ScreenFxCue + h.ScreenFx, ClockSync.ServerNow % 86400.0);
        SendSongsTo(peer);
        SendTracks(peer);
        foreach (var ((stadium, cam), op) in _crew) RpcId(peer, MethodName.Operated, stadium, cam, op);
    }

    // ---- the camera crew -------------------------------------------------------------------------------

    /// <summary>Client: asks to operate a camera (or, -1, to leave the one operated).</summary>
    public void AskCamera(int stadium, int cam)
    {
        if (Online) RpcId(1, MethodName.AskOperate, stadium, cam);
        else ServeOperate(1, stadium, cam);
    }

    /// <summary>Client: the operated camera's state, at most 20 times a second.</summary>
    public void SendCamera(int stadium, int cam, float[] state)
    {
        if (Online) RpcId(1, MethodName.CamState, stadium, cam, state);
    }

    /// <summary>Client: the operator cuts a camera to air (the show's operator only, as every cue).</summary>
    public void CutTo(int stadium, int cam) => SendCue(stadium, CueKind.Camera, cam, ClockSync.ServerNow % 86400.0);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskOperate(int stadium, int cam)
    {
        if (_server) ServeOperate(Multiplayer.GetRemoteSenderId(), stadium, cam);
    }

    private void ServeOperate(long peer, int stadium, int cam)
    {
        // a player works one camera: leaving it, or taking another, frees the last
        foreach (var key in _crew.Where(kv => kv.Value == peer && kv.Key.Stadium == stadium).Select(kv => kv.Key).ToList())
            Crew(key.Stadium, key.Cam, 0);
        if (cam < 0 || cam >= CameraRig.Names.Length) return;
        if (_crew.TryGetValue((stadium, cam), out long other) && other != 0 && other != peer)
        {
            Chat?.Tell(peer, $"Camera {cam + 1} ({CameraRig.Names[cam]}) is operated by someone else.", ChatKind.Error);
            return;
        }
        Crew(stadium, cam, peer);
    }

    /// <summary>Server (and offline): a camera's operator changed, told to everyone.</summary>
    private void Crew(int stadium, int cam, long peer)
    {
        if (peer == 0) _crew.Remove((stadium, cam));
        else _crew[(stadium, cam)] = peer;
        foreach (int p in Peers()) RpcId(p, MethodName.Operated, stadium, cam, peer);
        if (!Online) Operated(stadium, cam, peer);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Operated(int stadium, int cam, long peer)
    {
        if (peer == 0) _crew.Remove((stadium, cam));
        else _crew[(stadium, cam)] = peer;
        RigOf(stadium)?.Cameras.SetOperator(cam, peer);
        ConcertBroadcast.Instance?.Operating(stadium, cam, peer == Me ? true : null);
        if (peer == 0) ConcertBroadcast.Instance?.Operating(stadium, cam, false);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = Channel)]
    private void CamState(int stadium, int cam, float[] state)
    {
        if (!_server || state.Length > 16 || stadium < 0 || stadium >= StadiumCatalog.All.Length) return;
        if (!Array.TrueForAll(state, float.IsFinite)) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (!_crew.TryGetValue((stadium, cam), out long op) || op != sender) return;
        var s = StadiumCatalog.All[stadium];
        var here = s.Centre;
        foreach (int peer in Multiplayer.GetPeers())
            if (peer != sender && GetNodeOrNull<FootPlayer>("../Players/" + peer) is { } body && body.Global.HorizontalDistanceTo(here) < RelayRange)
                RpcId(peer, MethodName.CamPosed, stadium, cam, state);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = Channel)]
    private void CamPosed(int stadium, int cam, float[] state) => RigOf(stadium)?.Cameras.SetState(cam, state);

    /// <summary>Server: an operator who leaves gives the show back.</summary>
    public void PeerLeft(long peer)
    {
        foreach (var key in _crew.Where(kv => kv.Value == peer).Select(kv => kv.Key).ToList()) Crew(key.Stadium, key.Cam, 0);
        foreach (var stadium in _hosted.Where(kv => kv.Value.Operator == peer).Select(kv => kv.Key).ToList())
        {
            _hosted.Remove(stadium);
            SetRig(stadium, Array.Empty<byte>());
            SetSongs(stadium, null);
            Announce(stadium);
        }
    }

    // ---- an imported rig (#941) ------------------------------------------------------------------------

    /// <summary>Client: the operator sends a rig for their set (empty: back to the set's own); the reply comes in the chat.</summary>
    public string SendRig(int stadium, byte[] packed)
    {
        if (Online)
        {
            RpcId(1, MethodName.AskRig, stadium, packed);
            return "Sending the rig to the server...";
        }
        return ServeRig(1, stadium, packed);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskRig(int stadium, byte[] packed)
    {
        if (!_server) return;
        long sender = Multiplayer.GetRemoteSenderId();
        Chat?.Tell(sender, ServeRig(sender, stadium, packed), ChatKind.Private);
    }

    /// <summary>Server: only the set's operator puts a rig on it, and only one that checks out.</summary>
    private string ServeRig(long sender, int stadium, byte[] packed)
    {
        if (stadium < 0 || stadium >= StadiumCatalog.All.Length) return "No such stadium.";
        if (!_hosted.TryGetValue(stadium, out var h) || h.Seed < 0) return "Host a set first ('/concert host [seed]').";
        if (h.Operator != sender) return "Only the show's operator changes its rig.";
        if (packed.Length == 0)
        {
            SetRig(stadium, packed);
            return "The set's own rig is back.";
        }
        if (Mvr.RigData.Unpack(packed, out string? error) is not { } rig) return $"Rig refused: {error}.";
        SetRig(stadium, packed);
        return $"Rig {rig.Source}: {rig.Fixtures.Count} fixtures of {rig.Types.Count} types on the stage.";
    }

    /// <summary>Server (and offline): a stadium's rig changed, told to everyone; the stage is built again with it.</summary>
    private void SetRig(int stadium, byte[] packed)
    {
        if (packed.Length == 0 && !_rigs.ContainsKey(stadium)) return;
        foreach (int peer in Peers()) RpcId(peer, MethodName.RigSet, stadium, packed);
        RigSet(stadium, packed);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RigSet(int stadium, byte[] packed)
    {
        if (packed.Length == 0) _rigs.Remove(stadium);
        else if (Mvr.RigData.Unpack(packed, out string? error) is { } rig) _rigs[stadium] = (packed, rig);
        else
        {
            GD.PushWarning($"[concert] a rig from the server did not read: {error}");
            return;
        }
        if (SeedFor(stadium) != null) GetParent()?.GetNodeOrNull<ConcertDirector>(nameof(ConcertDirector))?.Rebuild(stadium);
    }

    private IEnumerable<int> Peers() => Online && Multiplayer.IsServer() ? Multiplayer.GetPeers() : Array.Empty<int>();

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskHost(int stadium, int seed)
    {
        if (!_server) return;
        long sender = Multiplayer.GetRemoteSenderId();
        string reply = ServeHost(sender, stadium, seed, Chat?.IsAdminPeer(sender) == true);
        Chat?.Tell(sender, reply, ChatKind.Private);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskCue(int stadium, int kind, float value, double at)
    {
        if (!_server) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (OperatorOf(stadium) != sender) return;
        ServeCue(stadium, kind, value, at);
    }

    private void ServeCue(int stadium, int kind, float value, double at)
    {
        if (!_hosted.TryGetValue(stadium, out var h)) return;
        switch ((CueKind)kind)
        {
            case CueKind.Go: h.Held = h.Held < 0 ? (int)ShowSection.Calm : (h.Held % 4) + 1; break;   // calm, groove, chorus, peak, calm...
            case CueKind.Section: h.Held = value < 0 ? -1 : Math.Clamp((int)value, 0, (int)ShowSection.Blackout); break;
            case CueKind.Bpm: h.Bpm = value; h.BpmAt = at; break;
            case CueKind.Blackout: h.Blackout = value > 0.5f; break;
            case CueKind.Master: h.Master = Math.Clamp(value, 0f, 1f); break;
            case CueKind.Voice: h.Voice = Math.Clamp(value, 0f, 1f); break;
            case CueKind.Music: h.Music = Math.Clamp(value, 0f, 1f); break;
            case CueKind.Emoji: h.Emoji = EmojiRules.Level(value); break;
            case CueKind.Motion:
                if (!float.IsFinite(value) || Math.Abs(value) > 255f) return;
                var parts = (MotionUse)(int)Math.Abs(value) & ConcertMotion.All;
                h.Motion = value > 0 ? h.Motion | parts : h.Motion & ~parts;
                break;
            case CueKind.Camera: h.Camera = value < 0 ? -1 : Math.Clamp((int)value, 0, ConcertCameras.Names.Length - 1); break;
            case CueKind.Fx:
                // a held screen effect is also kept, for who joins later
                if (value >= ScreenFxCue) h.ScreenFx = Math.Min((int)value - ScreenFxCue, ScreenFx.Count);
                // a shot of an effect: not state, a moment; every peer fires it at that instant
                foreach (int peer in Peers()) RpcId(peer, MethodName.Fired, stadium, (int)value, at);
                if (!Online) Fired(stadium, (int)value, at);
                return;
        }
        Announce(stadium);
    }

    /// <summary>Operator to server: one universe, only taken from the stadium's operator.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = Channel)]
    private void Frame(int stadium, int universe, byte[] data)
    {
        if (!_server || stadium < 0 || stadium >= StadiumCatalog.All.Length || data.Length > DmxPatch.Channels) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (OperatorOf(stadium) != sender) return;
        var s = StadiumCatalog.All[stadium];
        var here = s.Centre;
        // only to those near the stadium: a show is half a megabit a second
        foreach (int peer in Multiplayer.GetPeers())
            if (peer != sender && GetNodeOrNull<FootPlayer>("../Players/" + peer) is { } body
                && body.Global.HorizontalDistanceTo(here) < RelayRange)
                RpcId(peer, MethodName.Framed, stadium, universe, data);
    }

    // ---- the clients ------------------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void State(int stadium, int seed, long op, int held, bool blackout, float master, float bpm, double bpmAt, int camera, Vector3 mix, int motion)
    {
        if (seed < 0) { _hosted.Remove(stadium); _rigs.Remove(stadium); }
        else _hosted[stadium] = new Hosted
        {
            Seed = seed, Operator = op, Held = held, Blackout = blackout, Master = master, Bpm = bpm, BpmAt = bpmAt, Camera = camera,
            Voice = mix.X, Music = mix.Y, Emoji = mix.Z, Motion = (MotionUse)motion & ConcertMotion.All,
        };
        ApplyState(stadium);
    }

    /// <summary>What this peer shows for a stadium: its rig built again when the set changed, the cues put on it.</summary>
    private void ApplyState(int stadium)
    {
        var seed = SeedFor(stadium);
        if (_built.GetValueOrDefault(stadium) != seed)
        {
            _built[stadium] = seed;
            _screenPick.Remove(stadium);   // another set: the last one's screen effect does not carry over
            GetParent()?.GetNodeOrNull<ConcertDirector>(nameof(ConcertDirector))?.Rebuild(stadium);
        }
        if (RigOf(stadium) is { } rig)
        {
            ApplyCues(stadium, rig);
            // a rig built again keeps its crew
            foreach (var ((st, cam), op) in _crew)
                if (st == stadium) rig.Cameras.SetOperator(cam, op);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Fired(int stadium, int group, double at)
    {
        if (group >= ScreenFxCue)
        {
            _screenPick[stadium] = group - ScreenFxCue;
            if (RigOf(stadium) is { } rig) rig.ScreenPick = group - ScreenFxCue;
        }
        else if (group >= 0 && group < Enum.GetValues<RigGroup>().Length) RigOf(stadium)?.Desk.FireNow((RigGroup)group, at);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = Channel)]
    private void Framed(int stadium, int universe, byte[] data)
    {
        FramesReceived++;
        LastFrame = data;
        RigOf(stadium)?.TakeUniverse(universe, data);
    }

    // ---- the operator's input ----------------------------------------------------------------------

    /// <summary>Client-local <c>/concert input|patch</c>: the operator's own ports and files; null when the line is not ours. <paramref name="say"/> takes what comes later (MVR-xchange).</summary>
    public static string? RunLocal(string text, Action<string>? say = null)
    {
        if (!text.StartsWith("/concert ", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || Instance is not { } svc) return null;
        svc._say = say ?? svc._say;
        return parts[1] switch
        {
            "input" => svc.InputCommand(parts.Skip(2).ToArray()),
            "patch" => svc.ExportPatch(),
            "desk" => ConcertDeskUi.Instance?.OpenAnywhere() ?? "The light desk is not here.",
            "volume" => ConcertSound.SetVolume(string.Join(' ', parts.Skip(2))),
            "view" or "ndi" or "snap" or "camera" or "record" => ConcertBroadcast.Instance?.Command(parts.Skip(1).ToArray(), say) ?? "The broadcast is not running here.",
            "imag" => ConcertCameras.ImagCommand(parts.Skip(2).ToArray()),
            "debug" => ConcertBeatDebug.Instance?.Command(parts.Skip(1).ToArray()) ?? "The beat debug window is not here.",
            "export" => ConcertMvrTool.Export(),
            "import" => ConcertMvrTool.Import(string.Join(' ', parts.Skip(2))),
            "rigs" => ConcertMvrTool.List(),
            "videos" => ConcertMvrTool.Videos(string.Join(' ', parts.Skip(2))),
            "xchange" => ConcertMvrTool.Xchange(parts.Skip(2).ToArray(), say),
            _ => null,   // host, release, status: the server's
        };
    }

    private string InputCommand(string[] args)
    {
        Input ??= new ShowInput { Universes = 8 };
        if (args.Length == 0 || args[0] == "status")
            return $"Show input: Art-Net {(Input.ArtNetOn ? $"on ({Input.ArtNetPackets} packets)" : "off")}, "
                + $"sACN {(Input.SacnOn ? $"on ({Input.SacnPackets})" : "off")}, OSC {(Input.OscOn ? $"on ({Input.OscPackets})" : "off")}";
        bool on = args.Length < 2 || args[1] != "off";
        if (!on)
        {
            Input.StopAll();
            return "Show input off.";
        }
        return args[0] switch
        {
            "artnet" => Input.StartArtNet(),
            "sacn" => Input.StartSacn(),
            "osc" => Input.StartOsc(),
            "all" => string.Join("; ", Input.StartArtNet(), Input.StartSacn(), Input.StartOsc()),
            _ => "/concert input artnet|sacn|osc|all [on|off] | status",
        };
    }

    /// <summary>Writes the rig's patch for the controller: a CSV, one fixture a line, both protocols' numbering.</summary>
    private string ExportPatch()
    {
        int stadium = LocalStadium();
        if (RigOf(stadium) is not { } rig) return "No concert rig is loaded near you.";
        var e = rig.Event;
        var sb = new StringBuilder("id,group,type,channels,universe,artnet_port_address,sacn_universe,address,layout\n");
        foreach (var f in rig.Patch.Fixtures)
            sb.Append(CultureInfo.InvariantCulture, $"{f.Id},{f.Group},{f.Type.Name},{f.Type.Footprint},{f.Universe},{(Input?.ArtNetBase ?? 0) + f.Universe},"
                + $"{(Input?.SacnBase ?? 1) + f.Universe},{f.Address + 1},{string.Join('|', f.Type.Channels)}\n");
        string dir = ProjectSettings.GlobalizePath("user://concert");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"patch_{e.Seed}.csv");
        System.IO.File.WriteAllText(path, sb.ToString());
        return $"Patch of set {e.Seed} ({e.Artist}): {rig.Patch.Fixtures.Count} fixtures on {rig.Patch.Universes.Count} universes -> {path}";
    }

    private int LocalStadium() => Origin() is { } at ? StadiumNear(at) : 0;

    private GlobalPos? Origin() => Local?.Invoke() is { } p ? p.Global : null;

    public override void _Process(double delta)
    {
        ConcertMvrTool.Pump();
        PumpNewSongs();
        if (_server || !Online) PublishTracks();
        if (_server || Input == null) return;
        int stadium = LocalStadium();
        double now = RealClock.Now;
        Input.Drain((universe, data) =>
        {
            // here at once, and to the server for the others, throttled per universe
            RigOf(stadium)?.TakeUniverse(universe, data);
            if (!Online || !IsOperator(stadium)) return;
            if (now - _sentAt.GetValueOrDefault(universe, double.NegativeInfinity) < 1.0 / SendRate) return;
            _sentAt[universe] = now;
            RpcId(1, MethodName.Frame, stadium, universe, data);
        });
        while (Input.Cues.TryDequeue(out var m)) Cue(stadium, m);
    }

    /// <summary>An OSC message from the controller, as a cue on every peer.</summary>
    private void Cue(int stadium, OscMessage m)
    {
        double at = ClockSync.ServerNow % 86400.0;
        switch (m.Address.ToLowerInvariant())
        {
            case "/concert/host":
                if (Online) RpcId(1, MethodName.AskHost, stadium, m.Int(0, Random.Shared.Next(1, 100000)));
                else GD.Print($"[concert] {ServeHost(1, stadium, m.Int(0, 1), admin: true)}");
                return;
            case "/concert/go": SendCue(stadium, CueKind.Go, 0, at); return;
            case "/concert/section":
                float section = m.Args.Length > 0 && m.Args[0] is string name
                    ? Enum.TryParse<ShowSection>(name, true, out var s) ? (int)s : -1
                    : m.Float(0, -1);
                SendCue(stadium, CueKind.Section, section, at);
                return;
            case "/concert/bpm": SendCue(stadium, CueKind.Bpm, m.Float(0), at); return;
            case "/concert/blackout": SendCue(stadium, CueKind.Blackout, m.Float(0, 1), at); return;
            case "/concert/master": SendCue(stadium, CueKind.Master, m.Float(0, 1), at); return;
            case "/concert/camera": SendCue(stadium, CueKind.Camera, m.Int(0, 0) - 1, at); return;
            case "/concert/fx/flames": SendCue(stadium, CueKind.Fx, (int)RigGroup.Flames, at); return;
            case "/concert/fx/co2": SendCue(stadium, CueKind.Fx, (int)RigGroup.Co2, at); return;
            case "/concert/fx/confetti": SendCue(stadium, CueKind.Fx, (int)RigGroup.Confetti, at); return;
            case "/concert/fx/gerbs": SendCue(stadium, CueKind.Fx, (int)RigGroup.Gerbs, at); return;
            case "/concert/fx/pyro": SendCue(stadium, CueKind.Fx, (int)RigGroup.Airbursts, at); return;
        }
    }

    private void SendCue(int stadium, CueKind kind, float value, double at)
    {
        if (Online) RpcId(1, MethodName.AskCue, stadium, (int)kind, value, at);
        else
        {
            // offline this game is the server
            _hosted.TryAdd(stadium, new Hosted { Seed = RigOf(stadium)?.Event.Seed ?? -1, Operator = 1 });
            ServeCue(stadium, (int)kind, value, at);
        }
    }

    /// <summary>Offline <c>/concert host|release|status</c>: this game is the server.</summary>
    public string LocalCommand(string rest) => Command(1, rest, admin: true, Origin());
}
