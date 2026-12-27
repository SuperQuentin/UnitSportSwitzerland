using System.Collections.Concurrent;
using Godot;
using UnitSport.Net;
using UnitSport.Core;

namespace UnitSport.Audio.Cd;

/// <summary>
/// Every CD anyone has burnt on this server, at <c>World/CdLibrary</c> on the server and on every
/// client (RPCs route by node path). The server keeps the files under <c>user://cds</c> and the
/// list in <c>library.json</c> there; a client holds the list only, and gets the audio through
/// <see cref="CdCache"/> when a radio plays it. Offline this client is its own server, with the
/// same folder.
///
/// <para>
/// A CD is not an inventory item: it is a track in this shared list, which the radio menu
/// shows. Burning is one at a time and rate-limited per player, because each burn runs two
/// external tools on the server's CPU for a while.
/// </para>
///
/// <para>
/// A player can also keep CDs of their own (#168): burnt on their machine with the same
/// <see cref="CdBurner"/>, kept under <c>user://cds/personal</c>, listed only for them. They have
/// negative random ids so they never collide with the server's or another player's; a radio
/// playing one is heard by its owner only, since nobody else has the file.
/// </para>
/// </summary>
public partial class CdLibrary : Node
{
    public const string NodeName = "CdLibrary";

    /// <summary>The CD folder on this machine, absolute.</summary>
    public static string Directory => ProjectSettings.GlobalizePath("user://cds");

    /// <summary>This player's own CDs, on this machine, absolute.</summary>
    public static string PersonalDirectory => Path.Combine(Directory, "personal");

    private const string IndexFile = "library.json";

    /// <summary>
    /// The chess type beat (#370): the church radio's CD and the rat dance. The project keeps a copy
    /// for dev runs and checks, offline; an export leaves it out (not openly licensed, #718) and
    /// burns it from <see cref="RatBeatUrl"/> instead.
    /// </summary>
    public const string RatBeatRes = "res://assets/audio/chess_type_beat.ogg";

    /// <summary><see cref="CdInfo.Source"/> of the CD burnt from <see cref="RatBeatRes"/>.</summary>
    public const string RatBeatSource = "bundled:chess_type_beat";

    /// <summary>Where a release burns the chess type beat from (#718).</summary>
    public const string RatBeatUrl = "https://www.youtube.com/watch?v=EK2w6qA5zz8";

    /// <summary>
    /// The CDs every release starts with (#718), the chess type beat first: burnt from these links
    /// by the server (or the offline game) of an exported build, once each, one at a time, so no
    /// audio ships with the game. A CD burnt from one is marked <see cref="DefaultSource"/>.
    /// </summary>
    public static readonly string[] DefaultUrls =
    {
        RatBeatUrl,
        "https://www.youtube.com/watch?v=Zc4r7GGXAvw",
        "https://www.youtube.com/watch?v=WxJR8L3y4gY",
        "https://www.youtube.com/watch?v=PHfRJOZ5HpE",
        "https://www.youtube.com/watch?v=NAogfwwqwGY",
        "https://www.youtube.com/watch?v=6BEww_j1FmA",
        "https://www.youtube.com/watch?v=9mxD-mByh0U",
        "https://www.youtube.com/watch?v=zWMpmScHz9g",
        "https://www.youtube.com/watch?v=0wRYvsfhsR8",
        "https://www.youtube.com/watch?v=PGNiXGX2nLU",
    };

    /// <summary>
    /// The jazz playlist of the Montreux Jazz stage (#1394), burnt like <see cref="DefaultUrls"/> but played only there (<see cref="IsJazz"/>): copyright-free
    /// tracks only (CC BY ones credited), never committed as audio. Empty until the owner picks the tracks; the stage then runs on its made-up songs, lights only.
    /// </summary>
    public static readonly string[] JazzUrls = Array.Empty<string>();

    /// <summary>Whether a CD is one of the <see cref="JazzUrls"/>: the jazz stage plays these and only these, every other stage everything else.</summary>
    public static bool IsJazz(CdInfo cd) =>
        JazzUrls.Length > 0 && cd.Source.StartsWith("default:", StringComparison.Ordinal) && Array.IndexOf(JazzUrls, cd.Source["default:".Length..]) >= 0;

    /// <summary><see cref="CdInfo.Source"/> of the CD burnt from a <see cref="DefaultUrls"/> link.</summary>
    public static string DefaultSource(string url) => "default:" + url;

    /// <summary>What a CD burnt from a check's <c>--cdfixture</c> (or <c>--radiopersonal</c>) file is marked with.</summary>
    private const string FixturePrefix = "fixture:";

    /// <summary>The checks' fixture CDs burnt before they were marked (their file names in tools/*check.sh).</summary>
    private static readonly HashSet<string> LegacyFixtures = new() { "radiofixture", "radiofixture2", "radiopersonal", "carcdA", "carcdB" };

    /// <summary>
    /// A CD a check burnt from a test sound, not music: hidden from an exported game and its files
    /// deleted there (<see cref="DropFixtures"/>). The checks share the user folder with a release
    /// on the same machine, so their CDs used to show up in the player's radio.
    /// </summary>
    public static bool IsFixture(CdInfo cd) =>
        cd.Source.StartsWith(FixturePrefix, StringComparison.Ordinal) || (cd.Source.Length == 0 && LegacyFixtures.Contains(cd.Title));

    /// <summary>
    /// The shared CD of the chess type beat, or -1 while it is not burnt (or not yet listed here).
    /// Every peer knows it from the library, so the dance needs nothing replicated.
    /// </summary>
    public int RatBeatId { get; private set; } = -1;

    /// <summary>
    /// The chess type beat's grid, measured (onset autocorrelation, #370): 132.5 bpm, first hit at
    /// 0.10 s. The analyser hears it at half tempo with an offset off the grid, and the rat's intro
    /// and dance need the real one, so the server's copy of the CD carries these.
    /// </summary>
    public const float RatBeatBpm = 132.5f, RatBeatOffset = 0.10f;

    /// <summary>Whether this CD is the chess type beat.</summary>
    public static bool IsRatBeat(int cdId) => cdId >= 0 && Instance is { } lib && lib.RatBeatId == cdId;
    private const double BurnCooldown = 60;

    public static CdLibrary? Instance { get; private set; }

    private readonly Dictionary<int, CdInfo> _all = new();

    /// <summary>Every shared CD known here, by id.</summary>
    public IReadOnlyDictionary<int, CdInfo> All => _all;

    private readonly Dictionary<int, CdInfo> _personal = new();

    /// <summary>This player's own CDs (negative ids), never sent anywhere.</summary>
    public IReadOnlyDictionary<int, CdInfo> Personal => _personal;

    /// <summary>A CD by id, shared or personal; null when this peer does not know it.</summary>
    /// <summary>A check's CD (read from a copy of a library) made findable by its id, so the groove and the vocal are read for it as for a burnt one.</summary>
    internal void AddForCheck(CdInfo cd) => _all[cd.Id] = cd;

    public CdInfo? Find(int id) => id < 0 ? _personal.GetValueOrDefault(id) : _all.GetValueOrDefault(id);

    /// <summary>The Ogg of one of this player's own CDs, or null.</summary>
    public string? PersonalPath(int id)
    {
        if (!_personal.ContainsKey(id)) return null;
        string path = Path.Combine(PersonalDirectory, $"{id}.ogg");
        return File.Exists(path) ? path : null;
    }

    /// <summary>A CD was added or updated (or the whole list arrived).</summary>
    public event Action? Changed;

    /// <summary>Client (and offline): what the burner is doing with the link you gave it.</summary>
    public event Action<string>? BurnStatus;

    /// <summary>Server: may this peer burn a CD? Null allows everyone.</summary>
    public Func<long, bool>? MayBurn { get; set; }

    private bool _server;
    private bool _burning;
    private int _nextId = 1;
    private readonly Dictionary<long, double> _lastBurn = new();
    private readonly ConcurrentQueue<(long Peer, string Text)> _status = new();
    private readonly ConcurrentQueue<(long Peer, CdInfo? Cd, bool Personal, string Source, bool Upload)> _done = new();
    private readonly Queue<string> _fixtures = new();

    /// <summary>CDs whose <see cref="CdAnalysis"/> is missing or old (#725), re-analysed one at a time.</summary>
    private readonly Queue<(int Id, bool Personal)> _stale = new();
    private readonly ConcurrentQueue<(int Id, bool Personal, CdAnalysis? Analysis, bool NoFfmpeg)> _reanalysed = new();
    private bool _reanalysing, _noFfmpeg;

    /// <summary>Client: every CD dictionary received, as it came over the wire, for a check.</summary>
    internal static event Action<Godot.Collections.Dictionary>? Received;

    /// <summary>
    /// Stops this library's re-analysis when it leaves the tree (#1169): a world left behind used to
    /// keep separating its CD on a worker, and every join queued another beside it.
    /// </summary>
    private readonly CancellationTokenSource _backfillStop = new();

    /// <summary>
    /// One vocal separation in the process at a time (#1169), across every library: the network takes
    /// gigabytes while it runs, and a library just left may not have reached its next cancellation point.
    /// </summary>
    private static readonly SemaphoreSlim OneAnalysis = new(1, 1);

    /// <summary>What a queued burn of this process marks its CD with (a default link, the bundled beat).</summary>
    private readonly Dictionary<string, string> _sources = new();

    /// <summary><paramref name="server"/> for the dedicated server's copy, decided up front like <c>Bank</c>.</summary>
    public static CdLibrary Create(Node world, bool server)
    {
        var lib = new CdLibrary { Name = NodeName, _server = server };
        world.AddChild(lib);
        Instance = lib;
        return lib;
    }

    public override void _Ready()
    {
        // the server and the offline game own a library; a client's list comes from the server
        Load();
        if (!_server) LoadPersonal();
        if (_server) Multiplayer.PeerConnected += SendAll;
        EnsureRatBeat();
        EnsureDefaults();
        GiveFixtureMotion();
        BurnFixture();
        QueueBackfill();
    }

    public override void _ExitTree()
    {
        _backfillStop.Cancel();
        if (_server) Multiplayer.PeerConnected -= SendAll;
        if (Instance == this) Instance = null;
    }

    private bool Online => NetLink.Online(this);

    /// <summary>The copy that runs the burner: the server, or the client offline.</summary>
    private bool Owns => _server || !Online;

    /// <summary>
    /// Whether this process keeps the shared CDs' files in <see cref="Directory"/> (the server, or
    /// offline). A client joined to a server must not play its own folder: its ids name other songs.
    /// </summary>
    public bool OwnsFiles => Owns;

    // ---- client ---------------------------------------------------------------------------------

    /// <summary>
    /// Asks for a CD to be burnt from a link: for everyone (on the server) or, when
    /// <paramref name="personal"/>, for this player only, on this machine. Progress comes back on
    /// <see cref="BurnStatus"/>.
    /// </summary>
    public void RequestBurn(string url, bool personal = false)
    {
        url = url.Trim();
        if (url.Length == 0) return;
        if (!personal && !Owns) { RpcId(1, MethodName.RequestBurnRpc, url); return; }
        Begin(0, url, personal, out string refusal);
        if (refusal.Length > 0) BurnStatus?.Invoke(refusal);
    }

    /// <summary>
    /// Burns an audio file from this computer (#736). For "just for me", offline or on the host it
    /// is burnt here; on someone else's server it is uploaded (<see cref="CdUpload"/>), virus-scanned
    /// there and burnt into the shared list.
    /// </summary>
    public void BurnFile(string path, bool personal = false)
    {
        if (!File.Exists(path)) { BurnStatus?.Invoke("That file is gone."); return; }
        if (!personal && !Owns)
        {
            if (CdUpload.Instance is { } upload) upload.Send(path);
            return;
        }
        Begin(0, path, personal, out string refusal);
        if (refusal.Length > 0) BurnStatus?.Invoke(refusal);
    }

    /// <summary>
    /// Server: burns a player's upload that passed the virus scan (<see cref="CdUpload"/>) into the
    /// shared list; its folder is deleted once the burn is done, whatever came of it.
    /// </summary>
    internal bool BurnUpload(long peer, string file, string folder, out string refusal)
    {
        Begin(peer, file, false, out refusal, deleteAfter: folder);
        return refusal.Length == 0;
    }

    /// <summary>Server or offline: a status line for <paramref name="peer"/>'s burn box (0 = this process).</summary>
    internal void Report(long peer, string text) => _status.Enqueue((peer, text));

    /// <summary>Forgets one of this player's own CDs and deletes its files.</summary>
    public void RemovePersonal(int id)
    {
        if (!_personal.Remove(id)) return;
        foreach (string ext in new[] { ".ogg", ".json", ".voc.ogg", ".inst.ogg", ".lyr.json", ".motion" })
        {
            try { File.Delete(Path.Combine(PersonalDirectory, $"{id}{ext}")); }
            catch (Exception e) { GD.PushWarning($"[cd] could not delete personal CD {id}: {e.Message}"); }
        }
        SaveIndex(PersonalDirectory, _personal);
        Changed?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Status(string text) => BurnStatus?.Invoke(text);

    /// <summary>A new CD, or a new version of a listed one (same id: replaced, e.g. its analysis backfilled).</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Added(Godot.Collections.Dictionary cd)
    {
        Received?.Invoke(cd);
        var info = CdInfo.FromDict(cd);
        _all[info.Id] = Note(info);
        Changed?.Invoke();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Library(Godot.Collections.Array cds)
    {
        _all.Clear();
        RatBeatId = -1;
        foreach (var v in cds)
        {
            Received?.Invoke(v.AsGodotDictionary());
            var info = CdInfo.FromDict(v.AsGodotDictionary());
            _all[info.Id] = Note(info);
        }
        GD.Print($"[cd] library from the server: {_all.Count} CD(s)");
        Changed?.Invoke();
    }

    // ---- server ---------------------------------------------------------------------------------

    private void SendAll(long peer)
    {
        var list = new Godot.Collections.Array();
        foreach (var cd in _all.Values) list.Add(cd.ToDict());
        RpcId(peer, MethodName.Library, list);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestBurnRpc(string url)
    {
        if (!_server) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (url.Length > 512) { RpcId(sender, MethodName.Status, "That is not a link."); return; }
        if (MayBurn != null && !MayBurn(sender)) { RpcId(sender, MethodName.Status, "You may not burn CDs on this server."); return; }
        Begin(sender, url, false, out string refusal);
        if (refusal.Length > 0) RpcId(sender, MethodName.Status, refusal);
    }

    /// <summary>A shared burn that ended: who asked (0: this process), the link or file, whether it was an upload, and the CD (null: it failed).</summary>
    internal readonly record struct BurnEnd(long Peer, string Source, bool Upload, CdInfo? Cd, bool Refused = false);

    /// <summary>The library's owner: a shared burn ended, its CD already in the list and told to every client.</summary>
    internal event Action<BurnEnd>? Burnt;

    /// <summary>Server: an upload of <paramref name="peer"/>'s came to nothing before its burn; <paramref name="refused"/>: it was never let in (an earlier one may still be on its way).</summary>
    internal void UploadFailed(long peer, bool refused) => Burnt?.Invoke(new BurnEnd(peer, "", true, null, refused));

    /// <summary>Whether a burn of <paramref name="peer"/>'s would start now: none is running, and theirs of the last minute is over.</summary>
    internal bool CanBurn(long peer) =>
        !_burning && (peer == 0 || !_lastBurn.TryGetValue(peer, out double last) || Time.GetTicksMsec() / 1000.0 - last >= BurnCooldown);

    /// <summary>Whether a new CD's singer is still being separated, or waits for it.</summary>
    internal bool Analysing => _reanalysing || (_stale.Count > 0 && !_noFfmpeg);

    /// <summary>The library's owner: burns a link (<paramref name="localFiles"/>: or a file of this machine) into the shared list for <paramref name="peer"/> (0: this process), or says why not.</summary>
    internal bool TryBurn(long peer, string source, bool localFiles, out string refusal)
    {
        if (!Owns) { refusal = "Only the server burns its CDs."; return false; }
        if (!localFiles && !SongLink.Allowed(source)) { refusal = "Only YouTube links can be burnt."; return false; }
        Begin(peer, source, false, out refusal);
        return refusal.Length == 0;
    }

    /// <summary>Starts a burn on the worker, or says why not. <paramref name="peer"/> 0 = this process.</summary>
    private void Begin(long peer, string url, bool personal, out string refusal, string? deleteAfter = null)
    {
        refusal = "";
        // a file only from this process, or a player's upload the server has scanned (#736)
        bool localFile = (peer == 0 || deleteAfter != null) && File.Exists(url);
        if (!localFile && !SongLink.Allowed(url)) { refusal = "Only YouTube links can be burnt."; return; }
        if (_burning) { refusal = personal ? "Already burning a CD; try again when it is done." : "Someone is already burning a CD; try again in a minute."; return; }
        double now = Time.GetTicksMsec() / 1000.0;
        if (peer != 0 && _lastBurn.TryGetValue(peer, out double last) && now - last < BurnCooldown)
        {
            refusal = $"One CD a minute: {(int)(BurnCooldown - (now - last))} s to wait.";
            return;
        }
        // a file needs ffmpeg only; a link yt-dlp too
        string why = "";
        if (!(localFile ? CdBurner.FfmpegAvailable() : CdBurner.ToolsAvailable(out why)))
        {
            refusal = localFile ? "ffmpeg is missing: a file cannot be burnt here." : why;
            return;
        }

        _burning = true;
        _lastBurn[peer] = now;
        int id = personal ? NewPersonalId() : _nextId++;
        string? source = peer == 0 ? _sources.GetValueOrDefault(url) : null;
        // the chess type beat's grid is set by hand (Note): lay its downbeat and sections on that one
        bool ratBeat = source == RatBeatSource || source == DefaultSource(RatBeatUrl);
        var burner = new CdBurner
        {
            CdDirectory = personal ? PersonalDirectory : Directory,
            Grid = ratBeat ? (RatBeatBpm, RatBeatOffset) : null,
        };
        var progress = new Progress<string>(text => _status.Enqueue((peer, text)));
        GD.Print($"[cd] burning {(personal ? "personal " : "")}CD {id} for peer {peer}: {(localFile ? Path.GetFileName(url) : url)}");
        // The tools run for a while; RPCs must go out from _Process, so the results are queued.
        Task.Run(async () =>
        {
            CdInfo? cd = null;
            try
            {
                cd = await burner.BurnAsync(id, url, progress, CancellationToken.None);
                if (cd != null && source != null) cd = cd with { Source = source };
            }
            catch (Exception e) { _status.Enqueue((peer, $"Burn failed: {e.Message}")); }
            finally
            {
                // an upload is kept only as the re-encoded Ogg: the original goes (#736)
                if (deleteAfter != null)
                    try { System.IO.Directory.Delete(deleteAfter, recursive: true); }
                    catch (Exception e) { GD.PushWarning($"[cd] could not delete the upload {deleteAfter}: {e.Message}"); }
            }
            _done.Enqueue((peer, cd, personal, url, deleteAfter != null));
        });
    }

    public override void _Process(double delta)
    {
        while (_status.TryDequeue(out var s))
        {
            if (s.Peer == 0) BurnStatus?.Invoke(s.Text);
            else if (Online && Array.IndexOf(Multiplayer.GetPeers(), (int)s.Peer) >= 0) RpcId(s.Peer, MethodName.Status, s.Text);   // who asked may have left
        }
        while (_done.TryDequeue(out var d))
        {
            _burning = false;
            if (d.Cd is not { } cd)
            {
                if (!d.Personal) Burnt?.Invoke(new BurnEnd(d.Peer, d.Source, d.Upload, null));
                continue;
            }
            if (d.Personal)
            {
                _personal[cd.Id] = cd;
                SaveIndex(PersonalDirectory, _personal);
                GD.Print($"[cd] personal CD {cd.Id} ready: {cd.Describe()}");
                BurnStatus?.Invoke($"Burnt for you only: {cd.Title}");
                Changed?.Invoke();
                QueueVocal(cd.Id, true);
                continue;
            }
            // burnt for this computer's own folder before it joined a server (an exported game's default
            // CDs at start, #2126): its id names another song in the server's list, which it must not touch
            if (!Owns)
            {
                KeepOwn(cd.Id, _ => cd);
                GD.Print($"[cd] CD {cd.Id} ready, kept in this computer's own list (joined a server meanwhile): {cd.Describe()}");
                continue;
            }
            _all[cd.Id] = Note(cd);
            Save();
            GD.Print($"[cd] CD {cd.Id} ready: {cd.Describe()}");
            GiveFixtureMotion();
            Changed?.Invoke();
            if (_server && Online) Rpc(MethodName.Added, _all[cd.Id].ToDict());
            QueueVocal(cd.Id, false);
            Burnt?.Invoke(new BurnEnd(d.Peer, d.Source, d.Upload, _all[cd.Id]));
        }
        // online, the server's library is what plays (#1414): a client's default queue and backfill wait
        // for the next offline start, so they never take the cores the radio's audio thread needs
        bool owns = Owns;
        if (owns && !_burning && _fixtures.TryDequeue(out string? next))
        {
            Begin(0, next, false, out string refusal);
            if (refusal.Length > 0) GD.PushWarning($"[cd] fixture refused: {refusal}");
        }
        while (_reanalysed.TryDequeue(out var r)) Reanalysed(r.Id, r.Personal, r.Analysis, r.NoFfmpeg);
        if (owns && !_reanalysing && !_noFfmpeg && _stale.TryDequeue(out var stale)) Reanalyse(stale.Id, stale.Personal);
        ProcessLyrics(owns);
        ProcessMotion();
    }

    // ---- analysis backfill (#725) ---------------------------------------------------------------

    /// <summary>
    /// A CD just burnt, listed and playable, gets its singer on the backfill (#1405): separation and
    /// stems on a worker, the block to every client through <see cref="Reanalysed"/>. Not on a headless
    /// client (#1169: a check, never a player), as at start.
    /// </summary>
    private void QueueVocal(int id, bool personal)
    {
        if (!_server && DisplayServer.GetName() == "headless") return;
        if (!_stale.Contains((id, personal))) _stale.Enqueue((id, personal));
    }

    /// <summary>
    /// Queues every CD of this library (the shared one where this copy owns it, and this player's
    /// own) whose <see cref="CdAnalysis"/> is missing or older than the analyser. Its own flag, not
    /// the burn queue's, so a <c>--cdfixture</c> never waits behind it.
    /// </summary>
    private void QueueBackfill()
    {
        // a headless client is a check, never a player (#1169): it would separate the user's own CDs
        // for minutes, gigabytes at a time, and rewrite them; '/cd reanalyse' still queues them by hand
        if (!_server && DisplayServer.GetName() == "headless")
        {
            GD.Print("[cd] headless client: no analysis backfill at start");
            return;
        }
        if (Owns)
            foreach (var cd in _all.Values) if (CdAnalysis.IsStale(cd)) _stale.Enqueue((cd.Id, false));
        foreach (var cd in _personal.Values) if (CdAnalysis.IsStale(cd)) _stale.Enqueue((cd.Id, true));
        if (_stale.Count > 0) GD.Print($"[cd] analysing {_stale.Count} older CD(s) again");
        QueueLyricBackfill();
    }

    /// <summary>
    /// <c>/cd</c> (#1153), where the library lives: reports which analyser version each CD carries,
    /// or queues CDs for the backfill: the stale ones, all, or one id (forced even when current,
    /// e.g. after the vocal model arrived). Queuing is an admin's online.
    /// </summary>
    public string Command(string args, bool mayChange)
    {
        if (!CdCommand.TryParse(args, out var op, out int id, out string error)) return error;
        var cds = (Owns ? _all.Values.Select(c => (c, false)) : Enumerable.Empty<(CdInfo, bool)>())
            .Concat(_personal.Values.Select(c => (c, true))).ToList();
        if (op == CdCommand.Op.Report)
            return CdCommand.Describe(cds.Select(c => (c.Item1.Analysis?.Version ?? 0, c.Item1.Analysis?.VocalSource ?? "")),
                    CdAnalysis.CurrentVersion, _reanalysing, _stale.Count) + " "
                + CdCommand.DescribeLyrics(cds.Count(c => c.Item1.Lyrics != null), cds.Count, _lyricQueue.Count, _lyricRunning != null);
        if (!mayChange) return "Re-analysing CDs is an admin command.";
        if (op is CdCommand.Op.LyricsStale or CdCommand.Op.LyricsAll or CdCommand.Op.LyricsOne) return LyricCommand(op, id, cds);
        if (_noFfmpeg) return "ffmpeg is missing here: CDs cannot be analysed again.";
        int queued = 0;
        foreach (var (cd, personal) in cds)
        {
            bool want = op switch
            {
                CdCommand.Op.All => true,
                CdCommand.Op.One => cd.Id == id,
                _ => CdAnalysis.IsStale(cd),
            };
            if (!want || _stale.Contains((cd.Id, personal))) continue;
            _stale.Enqueue((cd.Id, personal));
            queued++;
        }
        if (op == CdCommand.Op.One && queued == 0 && !_stale.Any(s => s.Id == id)) return $"No CD {id} here.";
        GD.Print($"[cd] /cd queued {queued} CD(s) for analysis v{CdAnalysis.CurrentVersion}");
        return $"Queued {queued} CD(s) for analysis v{CdAnalysis.CurrentVersion} ({_stale.Count} waiting). '/cd analysis' shows progress.";
    }

    /// <summary>Decodes one CD's Ogg on a worker and analyses it on its stored grid; the result comes back through <see cref="_reanalysed"/>.</summary>
    private void Reanalyse(int id, bool personal)
    {
        var cd = personal ? _personal.GetValueOrDefault(id) : _all.GetValueOrDefault(id);
        if (cd == null) return;
        string ogg = Path.Combine(personal ? PersonalDirectory : Directory, $"{id}.ogg");
        if (!File.Exists(ogg)) return;
        _reanalysing = true;
        float bpm = cd.Bpm, offset = cd.BeatOffset;
        var stop = _backfillStop.Token;
        Task.Run(async () =>
        {
            CdAnalysis? analysis = null;
            bool noFfmpeg = false;
            bool held = false;
            try
            {
                await OneAnalysis.WaitAsync(stop);
                held = true;
                analysis = await CdBurner.ReanalyseAsync(ogg, bpm, offset, stop);
            }
            catch (OperationCanceledException) { GD.Print($"[cd] analysis of CD {id} stopped: the library left"); }
            catch (System.ComponentModel.Win32Exception) { noFfmpeg = true; }   // ffmpeg missing: skip quietly
            catch (Exception e) { GD.Print($"[cd] could not analyse CD {id} again: {e.Message}"); }
            finally { if (held) OneAnalysis.Release(); }
            _reanalysed.Enqueue((id, personal, analysis, noFfmpeg));
        });
    }

    /// <summary>Main thread: stores the new block in the list and the CD's files, and gives the server's to every client.</summary>
    private void Reanalysed(int id, bool personal, CdAnalysis? analysis, bool noFfmpeg)
    {
        _reanalysing = false;
        if (noFfmpeg) { _noFfmpeg = true; _stale.Clear(); return; }
        // queued for this computer's own folder before it joined a server (#2126): the server's CD of
        // that id is another song, so the block goes to the own list only
        if (!personal && !Owns)
        {
            if (analysis == null) return;
            DeleteTranscript(Directory, id);
            KeepOwn(id, mine => mine == null ? null : mine with { Analysis = analysis, Lyrics = Outdated(mine.Lyrics) });
            return;
        }
        var list = personal ? _personal : _all;
        if (analysis == null || !list.TryGetValue(id, out var cd)) return;
        // another stem: the words heard in the old one, and what was made of them, are due again (#2552)
        DeleteTranscript(personal ? PersonalDirectory : Directory, id);
        cd = cd with { Analysis = analysis, Lyrics = Outdated(cd.Lyrics) };
        GD.Print($"[cd] CD {id} analysed again (v{analysis.Version}, vocal {analysis.VocalSource}): {analysis.SectionStarts.Length} section(s), downbeat {analysis.Downbeat}");
        Store(cd, personal);
        if (!personal) KeepBeat(cd);
        AutoLyrics(cd, personal, force: true);
    }

    /// <summary>Main thread: a listed CD replaced in the list and its files, and the server's given to every client.</summary>
    private void Store(CdInfo cd, bool personal)
    {
        var list = personal ? _personal : _all;
        list[cd.Id] = cd;
        string dir = personal ? PersonalDirectory : Directory;
        SaveIndex(dir, list);
        try { Core.JsonStore.Save(Path.Combine(dir, $"{cd.Id}.json"), cd, CdInfo.Json); }
        catch (Exception e) { GD.PushWarning($"[cd] could not save CD {cd.Id}: {e.Message}"); }
        Changed?.Invoke();
        // Added replaces a listed id on the clients
        if (!personal && _server && Online) Rpc(MethodName.Added, cd.ToDict());
    }

    // ---- storage --------------------------------------------------------------------------------

    private void Load()
    {
        if (!Owns) return;
        foreach (var cd in LoadIndex(Directory))
        {
            _all[cd.Id] = Note(cd);
            _nextId = Math.Max(_nextId, cd.Id + 1);
        }
        if (DropFixtures(Directory, _all)) Save();
        GD.Print($"[cd] library: {_all.Count} CD(s) in {Directory}");
    }

    private void LoadPersonal()
    {
        foreach (var cd in LoadIndex(PersonalDirectory))
            if (cd.Id < 0) _personal[cd.Id] = cd;
        if (DropFixtures(PersonalDirectory, _personal)) SaveIndex(PersonalDirectory, _personal);
        if (_personal.Count > 0) GD.Print($"[cd] {_personal.Count} personal CD(s) in {PersonalDirectory}");
    }

    private void Save() => SaveIndex(Directory, _all);

    /// <summary>
    /// Rewrites one CD of this computer's own folder (its index and its .json) while the list in
    /// memory is a server's (#2126): <paramref name="change"/> gets the CD as the index has it (null
    /// when absent) and returns the new one, or null to leave it.
    /// </summary>
    private static void KeepOwn(int id, Func<CdInfo?, CdInfo?> change)
    {
        var own = LoadIndex(Directory).ToDictionary(c => c.Id);
        if (change(own.GetValueOrDefault(id)) is not { } cd) return;
        own[id] = cd;
        SaveIndex(Directory, own);
        try { Core.JsonStore.Save(Path.Combine(Directory, $"{id}.json"), cd, CdInfo.Json); }
        catch (Exception e) { GD.PushWarning($"[cd] could not save CD {id}: {e.Message}"); }
    }

    /// <summary>
    /// An exported game (not a check burning its own) forgets the checks' fixture CDs and deletes
    /// their files. True when it removed any, so the caller rewrites the index.
    /// </summary>
    private static bool DropFixtures(string directory, Dictionary<int, CdInfo> cds)
    {
        if (!OS.HasFeature("template") || CmdArgs.Has("--cdfixture") || CmdArgs.Has("--radiopersonal")) return false;
        bool any = false;
        foreach (var cd in cds.Values.Where(IsFixture).ToList())
        {
            cds.Remove(cd.Id);
            any = true;
            foreach (string ext in new[] { ".ogg", ".json", ".voc.ogg", ".inst.ogg", ".lyr.json", ".motion" })
            {
                try { File.Delete(Path.Combine(directory, $"{cd.Id}{ext}")); }
                catch (Exception e) { GD.PushWarning($"[cd] could not delete fixture CD {cd.Id}{ext}: {e.Message}"); }
            }
            GD.Print($"[cd] dropped the check's fixture CD {cd.Id} ({cd.Title})");
        }
        return any;
    }

    private static readonly System.Text.Json.JsonSerializerOptions IndexJson = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>The CDs listed in a folder's index whose audio is still there.</summary>
    private static List<CdInfo> LoadIndex(string directory)
    {
        return Core.JsonStore.Load<List<CdInfo>>(Path.Combine(directory, IndexFile), IndexJson)
            .Where(cd => File.Exists(Path.Combine(directory, $"{cd.Id}.ogg"))).ToList();
    }

    private static void SaveIndex(string directory, Dictionary<int, CdInfo> cds)
    {
        try
        {
            var list = cds.Values.OrderBy(c => c.Id).ToList();
            Core.JsonStore.Save(Path.Combine(directory, IndexFile), list, IndexJson);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[cd] could not save {directory}: {e.Message}");
        }
    }

    /// <summary>A negative id nobody else will pick: random, so two players' own CDs never meet.</summary>
    private int NewPersonalId()
    {
        int id;
        do id = -Random.Shared.Next(1, int.MaxValue);
        while (_personal.ContainsKey(id));
        return id;
    }

    /// <summary>Remembers the chess type beat's id (bundled or from its link), and gives it its measured grid.</summary>
    private CdInfo Note(CdInfo cd)
    {
        if (cd.Source != RatBeatSource && cd.Source != DefaultSource(RatBeatUrl)) return cd;
        RatBeatId = cd.Id;
        return cd with { Bpm = RatBeatBpm, BeatOffset = RatBeatOffset };
    }

    /// <summary>
    /// The server (or offline game) burns the shipped chess type beat into the shared list once, the
    /// way a fixture is burnt: ffmpeg encodes it and the analyser finds its tempo and first beat,
    /// which the rat dance and its intro run on. The res:// file sits in the pck in an export, so it
    /// is copied out first; its name is the CD's title.
    /// </summary>
    private void EnsureRatBeat()
    {
        if (!Owns || RatBeatId >= 0) return;
        try
        {
            if (!Godot.FileAccess.FileExists(RatBeatRes)) return;   // an export: EnsureDefaults burns it from its link
            using var src = Godot.FileAccess.Open(RatBeatRes, Godot.FileAccess.ModeFlags.Read);
            if (src == null) { GD.PushWarning($"[cd] could not open {RatBeatRes}: no chess type beat"); return; }
            byte[] song = src.GetBuffer((long)src.GetLength());
            if (TakeKeptBeat(song)) return;
            string dir = Path.Combine(Directory, "_bundled");
            System.IO.Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "Chess Type Beat.ogg");
            File.WriteAllBytes(file, song);
            _sources[file] = RatBeatSource;
            _fixtures.Enqueue(file);
            GD.Print("[cd] burning the chess type beat");
        }
        catch (Exception e)
        {
            GD.PushWarning($"[cd] could not burn the chess type beat: {e.Message}");
        }
    }

    /// <summary>
    /// An exported build (or <c>--defaultcds</c>, to try it from the editor) burns every
    /// <see cref="DefaultUrls"/> link it has no CD of yet, through the fixture queue. Dev runs and
    /// checks skip it: they stay offline, and a fixture would wait behind the downloads. A link that
    /// fails (no internet, a video gone) is tried again on the next start.
    /// </summary>
    private void EnsureDefaults()
    {
        if (!Owns || !(OS.HasFeature("template") || CmdArgs.Has("--defaultcds"))) return;
        var have = _all.Values.Select(c => c.Source).ToHashSet();
        foreach (string url in DefaultUrls.Concat(JazzUrls))
        {
            if (have.Contains(DefaultSource(url)) || (url == RatBeatUrl && (RatBeatId >= 0 || _sources.ContainsValue(RatBeatSource)))) continue;
            _sources[url] = DefaultSource(url);
            _fixtures.Enqueue(url);
        }
        if (_fixtures.Count > 0) GD.Print($"[cd] burning the default CDs: {_fixtures.Count} to go");
    }

    /// <summary>
    /// <c>--cdfixture &lt;audio file&gt;</c>: burns a local file at boot, once, so a loopback test
    /// has a CD without yt-dlp or the internet (ffmpeg still runs).
    /// </summary>
    private void BurnFixture()
    {
        if (!Owns) return;
        var args = CmdArgs.All;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] != "--cdfixture") continue;
            string file = args[i + 1];
            if (!File.Exists(file)) { GD.PushWarning($"[cd] fixture not found: {file}"); continue; }
            string title = Path.GetFileNameWithoutExtension(file);
            if (_all.Values.Any(c => c.Title == title)) { GD.Print($"[cd] fixture already burnt: {title}"); continue; }
            _sources[file] = FixturePrefix + title;   // marked, so an exported game drops it
            _fixtures.Enqueue(file);   // one at a time, from _Process
        }
    }
}
