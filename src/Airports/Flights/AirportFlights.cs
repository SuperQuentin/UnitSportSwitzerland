using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Net.Accounts;
using HttpClient = System.Net.Http.HttpClient;

namespace UnitSport.Airports.Flights;

/// <summary>
/// The flights in the running game (#2581), at <c>World/Flights</c> on both sides: <see cref="Book"/> and <see cref="Now"/> are what
/// everything else reads. The server owns the clock (<see cref="FlightClock"/>) and the live packs and hands both to each client,
/// so all work out the same flights; offline this machine is the server.
/// </summary>
public partial class AirportFlights : Node
{
    public const string NodeName = "Flights";
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    public static AirportFlights? Instance { get; private set; }

    private readonly FlightLibrary _library = new(FlightLibrary.Recorded(typeof(AirportFlights).Assembly));
    private readonly ConcurrentQueue<FlightPack> _fetched = new();
    private readonly CancellationTokenSource _stop = new();
    private FlightClock _clock = new(FlightClockMode.Real, null, Core.Calendar.Today, []);
    private bool _server, _told;
    private double _nextLook;

    /// <param name="server">A dedicated or hosted server; false for a client's world, which owns its flights only while offline.</param>
    public static AirportFlights Create(Node world, bool server)
    {
        var f = new AirportFlights { Name = NodeName, _server = server };
        world.AddChild(f);
        return f;
    }

    /// <summary>The moment to ask a book with: UTC under the real clock, simulated time under the game's.</summary>
    public static DateTime Now => Instance is { } i ? i._clock.Now(ClockSync.ServerUnixNow, ClockSync.SimNow) : DateTime.UtcNow;

    /// <summary>The date at the airports: the server's, whatever this machine's own is (#3281).</summary>
    public static DateOnly Day => Instance?._clock.Day ?? Core.Calendar.Today;

    public static FlightClockMode Mode => Instance?._clock.Mode ?? FlightClockMode.Real;

    /// <summary>An airport's flights by its ICAO or IATA code; null when it has no schedule, there is no world,
    /// or this is a server's client that has not had its clock yet: what it would show till then is not what the others see.</summary>
    public static FlightPlanBook? Book(string code) => Instance is { } i && (i.Owner || i._told) && i._library.FindAirport(code) is { } a ? i._library.Book(a.Icao, i._clock) : null;

    /// <summary>For another thread: makes an airport's book there, and is asked for again when <see cref="Version"/> changes.</summary>
    public static Func<FlightPlanBook>? Maker(string icao) => Instance is { } i ? i._library.Maker(icao, i._clock) : null;
    public static int Version => Instance?._library.Version ?? 0;

    public static IEnumerable<AirportInfo> Airports => Instance?._library.Airports ?? [];

    /// <summary>What an airport has (from its <c>AirportSite</c>): call it on every peer, with the same.</summary>
    public static void SetSite(AirportInfo airport, string zone, AirportFacilities site) => Instance?._library.SetSite(airport, zone, site);

    /// <summary>This process decides: the server, or a world with no server. A client that has been told keeps what it was told.</summary>
    private bool Owner => _server || !_told && !NetLink.Online(this);

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        _stop.Cancel();
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        if (!Owner) return;
        DateTime? pinned = Core.Calendar.Pinned is null ? null : World.WorldClock.BodiesUtc.AddSeconds(-ClockSync.SimNow);
        _clock = _clock with { Mode = GameSettings.Current.FlightClock, PinnedBase = pinned };
        StartFetching();
    }

    public override void _Process(double delta)
    {
        if (RealClock.Now < _nextLook) return;
        _nextLook = RealClock.Now + 0.5;
        if (!Owner) return;
        while (_fetched.TryDequeue(out var pack))
            if (_library.SetLive(pack, Now)) SendPack(pack, 0);
        var sky = World.DayNight.Instance;
        bool there = _server ? World.WorldClock.Active : sky != null;
        var clock = _clock with { Mode = GameSettings.Current.FlightClock, Day = Core.Calendar.Today };
        if (there) clock = _server ? clock.Watch(ClockSync.SimNow / 60, World.WorldClock.Hour, World.WorldClock.MinutesPerDay)
            : clock.Watch(ClockSync.SimNow / 60, sky!.Hour, sky.MinutesPerDay);
        if (clock == _clock) return;
        _clock = clock;
        _library.ClockChanged();
        if (_server) SendClock(0);
    }

    // ---- the wire: server to clients ---------------------------------------------------------

    /// <summary>Server: the clock and the live packs, to a peer that joined.</summary>
    public void SendTo(long peer)
    {
        SendClock(peer);
        foreach (var (pack, _) in _library.Live.ToList()) SendPack(pack, peer);
    }

    private void SendClock(long peer)
    {
        double pinned = _clock.PinnedBase is { } b ? (b - DateTime.UnixEpoch).TotalSeconds : double.NaN;
        double[] sky = [.. _clock.Sky.SelectMany(a => new[] { a.Sim, a.Sky, a.MinutesPerDay })];
        if (peer == 0) { if (NetLink.Online(this)) Rpc(MethodName.Clock, (int)_clock.Mode, pinned, _clock.Day.DayNumber, sky); }
        else RpcId(peer, MethodName.Clock, (int)_clock.Mode, pinned, _clock.Day.DayNumber, sky);
    }

    private void SendPack(FlightPack pack, long peer)
    {
        if (!_server || peer == 0 && !NetLink.Online(this)) return;
        byte[] zip = FlightPack.Zip(Encoding.UTF8.GetBytes(pack.ToJson()));
        string[] pins = FlightLibrary.WritePins(_library.Live.First(l => l.Pack == pack).Pins);
        if (peer == 0) Rpc(MethodName.Live, zip, pins);
        else RpcId(peer, MethodName.Live, zip, pins);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Clock(int mode, double pinned, int day, double[] sky)
    {
        if (!Enum.IsDefined((FlightClockMode)mode) || sky.Length % 3 != 0) return;
        if (!_told) _library.ClearLive();   // what this machine had fetched for itself
        _told = true;
        _stop.Cancel();
        var anchors = new SkyAnchor[sky.Length / 3];
        for (int i = 0; i < anchors.Length; i++) anchors[i] = new SkyAnchor(sky[3 * i], sky[3 * i + 1], sky[3 * i + 2]);
        _clock = new FlightClock((FlightClockMode)mode, double.IsNaN(pinned) ? null : DateTime.UnixEpoch.AddSeconds(pinned), DateOnly.FromDayNumber(day), anchors);
        _library.ClockChanged();
        GD.Print($"[flights] the server's clock: {_clock.Mode}, {anchors.Length} sky anchors");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Live(byte[] zip, string[] pins)
    {
        if (FlightPack.Unzip(zip) is not { } json || FlightPack.Parse(json) is not { } pack) { GD.PushWarning("[flights] a live pack could not be read"); return; }
        _library.SetLive(pack, Now, FlightLibrary.ReadPins(pins));
        GD.Print($"[flights] live {pack.Airport.Icao}: {pack.Rows.Count} rows, {pins.Length} aircraft parked");
    }

    // ---- the flight service ------------------------------------------------------------------

    /// <summary>
    /// Asks the flight service for live packs every five minutes: <c>--flights-url</c>, or the official site's <c>/flights/</c>. A test
    /// run fetches nothing unless it is given one, and an older pack than its days is no longer used by itself.
    /// </summary>
    private void StartFetching()
    {
        string? given = CmdArgs.Value("--flights-url");
        bool quiet = given == null && (GameSettings.TestRun || Systems.Narrowed || CmdArgs.Has("--world") || WorldChoice.Active != null || Core.Calendar.Pinned != null
            || !_server && DisplayServer.GetName() == "headless");
        string url = given ?? (AccountRules.SiteOf(Account.Official.Url) is { Length: > 0 } site ? site + "/flights/" : "");
        if (quiet || url.Length == 0) return;
        if (!url.EndsWith('/')) url += "/";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
        {
            GD.PushWarning($"[flights] '{url}' is not an http(s) URL");
            return;
        }
        string dir = ProjectSettings.GlobalizePath("user://flights");
        var ct = _stop.Token;
        _ = Task.Run(() => Fetch(baseUri, dir, ct), ct);
    }

    private async Task Fetch(Uri baseUri, string dir, CancellationToken ct)
    {
        foreach (var p in FlightPackStore.Load(dir)) _fetched.Enqueue(p);
        using var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli, ConnectTimeout = TimeSpan.FromSeconds(5), MaxAutomaticRedirections = 3,
        }) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GameClient/1.0");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await FlightPackStore.SyncAsync(http, baseUri, dir, ct).ConfigureAwait(false) is { Count: > 0 } changed)
                {
                    foreach (var p in changed) _fetched.Enqueue(p);
                    GD.Print($"[flights] live packs from {baseUri}: {string.Join(' ', changed.Select(p => p.Airport.Icao))}");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            // any failure: a phone's TLS throws its own (#1032); the recorded week stands in
            catch (Exception e) { GD.Print($"[flights] sync failed, keeping what there is: {e.Message}"); }
            try { await Task.Delay(Every, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    // ---- /flights ----------------------------------------------------------------------------

    /// <summary>
    /// <c>/flights [airport] [arrivals | departures]</c>, answered by whoever is asked from its own book. Without an airport: the
    /// nearest to <paramref name="at"/>, or the first.
    /// </summary>
    public static string[] Command(string[] args, GlobalPos? at, out bool failed)
    {
        failed = true;
        if (Instance is not { } i) return ["There are no flights here."];
        if (!FlightsText.TryParse(args, i._library.FindAirport, out var airport, out var way, out string error)) return [error];
        if (airport is null)
        {
            var here = at is { } p ? new AirportInfo("", "", "", "", "", p.Geodetic.LatDeg, p.Geodetic.LonDeg) : null;
            airport = here is null ? i._library.Airports.FirstOrDefault() : i._library.Airports.MinBy(a => RuleSchedule.Distance(a, here));
        }
        if (airport is null || i._library.Book(airport.Icao, i._clock) is not { } book) return ["No airport here has flights."];
        failed = false;
        return FlightsText.Reply(book, Now, i._clock.Mode, way);
    }
}
