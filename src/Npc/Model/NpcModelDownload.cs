using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

public enum NpcDownloadState { NotDownloaded, Downloading, Checking, Ready, Failed }

/// <summary>
/// The download of <see cref="NpcModelFile"/> (#2377), opt-in: <c>&lt;file&gt;.part</c>, then checked (size and sha256) and renamed. Never on
/// the calling thread. A broken download keeps its part and resumes with a Range request when asked again (from scratch if the server
/// ignores Range); <see cref="Cancel"/> removes it, as the updater does; <see cref="Stop"/> (the game quits) keeps it. https only, and
/// redirects only to https. The request carries a fixed User-Agent and Range, nothing of the player's.
/// </summary>
public sealed class NpcModelDownload : IDisposable
{
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);
    private const long SpareBytes = 64L << 20;

    private readonly NpcModelFile _file;
    private readonly string _dir;
    private readonly Func<string, long> _freeSpace;
    private readonly bool _allowHttp;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private volatile bool _removePart;
    private long _done;
    private volatile string _error = "";
    private volatile int _state;

    /// <summary>Raised on a worker thread when a run ends: Ready, Failed or NotDownloaded (cancelled).</summary>
    public event Action<NpcDownloadState>? Finished;

    /// <param name="freeSpace">Free bytes where a path lives, or -1 when unknown (the real one is <see cref="FreeBytes"/>).</param>
    /// <param name="allowHttp">Tests only: the first address may be plain http (a redirect never may).</param>
    public NpcModelDownload(NpcModelFile file, string dir, Func<string, long>? freeSpace = null, bool allowHttp = false)
    {
        (_file, _dir, _freeSpace, _allowHttp) = (file, dir, freeSpace ?? FreeBytes, allowHttp);
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("UnitSportSwitzerland");
        _state = (int)(file.IsComplete(dir) ? NpcDownloadState.Ready : NpcDownloadState.NotDownloaded);
    }

    public NpcDownloadState State => (NpcDownloadState)_state;
    public long Done => Interlocked.Read(ref _done);
    public string Error => _error;
    public NpcModelFile File => _file;

    /// <summary>Bytes of a part left from an earlier run (shown as "resumes at").</summary>
    public long PartBytes => System.IO.File.Exists(_file.PartIn(_dir)) ? new FileInfo(_file.PartIn(_dir)).Length : 0;

    public static long FreeBytes(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "";
            return root.Length == 0 ? -1 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return -1; }
    }

    /// <summary>Starts (or resumes) the download; false if one is running or the file is there already.</summary>
    public bool Start()
    {
        lock (_lock)
        {
            if (State is NpcDownloadState.Downloading or NpcDownloadState.Checking or NpcDownloadState.Ready) return false;
            _cts = new CancellationTokenSource();
            _removePart = false;
            _error = "";
            _state = (int)NpcDownloadState.Downloading;
            var token = _cts.Token;
            _ = Task.Run(() => Run(token));
            return true;
        }
    }

    /// <summary>The player cancels: the part is removed.</summary>
    public void Cancel() { _removePart = true; _cts?.Cancel(); }

    /// <summary>The game quits: the part stays, so the next ask resumes.</summary>
    public void Stop() => _cts?.Cancel();

    /// <summary>Removes the file and any part (not while running). The caller stops whatever has the file open first.</summary>
    public bool Delete()
    {
        lock (_lock)
        {
            if (State is NpcDownloadState.Downloading or NpcDownloadState.Checking) return false;
            try
            {
                foreach (string f in new[] { _file.PathIn(_dir), _file.PartIn(_dir) }) System.IO.File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _error = $"Could not delete the file: {e.Message}";
                return false;
            }
            _state = (int)NpcDownloadState.NotDownloaded;
            _error = "";
            Interlocked.Exchange(ref _done, 0);
            return true;
        }
    }

    private void Fail(string why, bool keepPart)
    {
        if (!keepPart) TryDelete(_file.PartIn(_dir));
        _error = why;
        _state = (int)NpcDownloadState.Failed;
    }

    private static void TryDelete(string path)
    {
        try { System.IO.File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task Run(CancellationToken ct)
    {
        try { await Download(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (_removePart) { TryDelete(_file.PartIn(_dir)); Interlocked.Exchange(ref _done, 0); }
            _state = (int)NpcDownloadState.NotDownloaded;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            // a broken connection or a full disk: the part stays, asking again resumes
            Fail(e is OperationCanceledException ? "The connection stopped answering." : e.Message, keepPart: true);
        }
        Finished?.Invoke(State);
    }

    private async Task Download(CancellationToken ct)
    {
        Directory.CreateDirectory(_dir);
        string part = _file.PartIn(_dir), final = _file.PathIn(_dir);
        long have = System.IO.File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > _file.Size) { TryDelete(part); have = 0; }

        long free = _freeSpace(_dir);
        if (free >= 0 && free < _file.Size - have + SpareBytes)
        {
            Fail($"Not enough free disk space: {NpcModelFile.Gb(_file.Size - have + SpareBytes)} needed, {NpcModelFile.Gb(free)} free.", keepPart: true);
            return;
        }

        // a whole part is there when the game quit during the check: only the check is left
        if (have == _file.Size) Interlocked.Exchange(ref _done, have);
        else if (!await Fetch(part, have, ct).ConfigureAwait(false)) return;

        _state = (int)NpcDownloadState.Checking;
        string? bad = await Task.Run(() => Check(part), CancellationToken.None).ConfigureAwait(false);
        if (bad != null) { Fail(bad, keepPart: false); Interlocked.Exchange(ref _done, 0); return; }
        System.IO.File.Move(part, final, overwrite: true);
        _state = (int)NpcDownloadState.Ready;
    }

    /// <summary>Writes the missing bytes to the part; false (state set) when the server's answer is not usable.</summary>
    private async Task<bool> Fetch(string part, long have, CancellationToken ct)
    {
        using var resp = await Open(have, ct).ConfigureAwait(false);
        if (resp == null) return false;
        bool resumed = resp.StatusCode == HttpStatusCode.PartialContent;
        if (resumed && resp.Content.Headers.ContentRange?.From != have)
        {
            Fail("The server answered with the wrong part of the file.", keepPart: false);
            return false;
        }
        if (!resumed) have = 0;   // 200: the server ignored Range and sends the whole file
        Interlocked.Exchange(ref _done, have);

        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
            var buffer = new byte[1 << 20];
            while (true)
            {
                cts.CancelAfter(Stall);
                int n = await body.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
                if (n == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                if (Interlocked.Add(ref _done, n) > _file.Size) break;
            }
        }
        if (Done < _file.Size) throw new IOException("The connection ended before the whole file arrived.");
        return true;
    }

    /// <summary>Why the part is not the model (and is deleted by the caller), or null.</summary>
    private string? Check(string part)
    {
        long size = new FileInfo(part).Length;
        if (size != _file.Size) return $"The file has the wrong size ({size} bytes, not {_file.Size}); it was deleted.";
        using var stream = System.IO.File.OpenRead(part);
        string sha = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return sha == _file.Sha256 ? null : "The file did not match its checksum, so it was deleted. Try again.";
    }

    /// <summary>The first response worth reading: a 200, or a 206 when resuming. Null (state set) otherwise.</summary>
    private async Task<HttpResponseMessage?> Open(long have, CancellationToken ct)
    {
        var url = _file.Url;
        if (url.Scheme != Uri.UriSchemeHttps && !(_allowHttp && url.Scheme == Uri.UriSchemeHttp))
        {
            Fail("The download address is not https.", keepPart: true);
            return null;
        }
        for (int hop = 0; hop < 5; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Found or HttpStatusCode.Moved or HttpStatusCode.MovedPermanently or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect or HttpStatusCode.SeeOther)
            {
                var next = NpcModelFile.SafeRedirect(url, resp.Headers.Location?.OriginalString);
                resp.Dispose();
                if (next == null) { Fail("The server redirected the download to an address that is not https; it was refused.", keepPart: true); return null; }
                url = next;
                continue;
            }
            if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                resp.Dispose();
                TryDelete(_file.PartIn(_dir));
                if (have == 0) { Fail("The server did not accept the request (HTTP 416).", keepPart: false); return null; }
                have = 0;   // the part is not of this file: start again
                url = _file.Url;
                continue;
            }
            if (resp.StatusCode == HttpStatusCode.OK && resp.Content.Headers.ContentLength is { } len && len != _file.Size)
            {
                resp.Dispose();
                Fail($"The server's file has the wrong size ({len} bytes, not {_file.Size}).", keepPart: false);
                return null;
            }
            if (resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent) return resp;
            int code = (int)resp.StatusCode;
            resp.Dispose();
            Fail($"The server answered HTTP {code}.", keepPart: true);
            return null;
        }
        Fail("Too many redirects.", keepPart: true);
        return null;
    }

    public void Dispose() { Stop(); _http.Dispose(); }
}
