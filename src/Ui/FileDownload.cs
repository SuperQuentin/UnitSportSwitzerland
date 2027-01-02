using Godot;

namespace UnitSport.Ui;

/// <summary>
/// Files downloaded one after the other behind one progress modal with Cancel: the updater's (#532) and the
/// realistic pack's (#3299). Each arrives as <c>path.part</c> and takes its name only when complete, unless the
/// caller keeps the part to check it first. A modal that replaces the progress one (release notes arriving) only
/// hides it: it comes back once that is closed. Frees itself when done, failed or cancelled.
/// </summary>
public partial class FileDownload : Node
{
    public sealed record Job(string Url, string Path, long Size);

    private static readonly string[] Headers = { "User-Agent: UnitSportSwitzerland" };

    private readonly Queue<Job> _jobs = new();
    private Job? _job;
    private HttpRequest? _request;
    private long _doneBytes, _totalBytes;
    private Control _host = null!;
    private string _title = "";
    private bool _keepPart;
    private Action _done = null!, _cancelled = null!;
    private Action<string> _failed = null!;
    private Modal? _modal;
    private ProgressBar? _bar;
    private Label? _status;

    /// <summary>Starts the downloads as a child of <paramref name="owner"/>.</summary>
    /// <param name="keepPart">Leave the finished file as <c>.part</c>: the caller checks it and renames it.</param>
    public static FileDownload Start(Node owner, Control host, string title, IEnumerable<Job> jobs,
        Action done, Action<string> failed, Action cancelled, bool keepPart = false)
    {
        var d = new FileDownload
        {
            Name = "FileDownload", ProcessMode = ProcessModeEnum.Always,
            _host = host, _title = title, _done = done, _failed = failed, _cancelled = cancelled, _keepPart = keepPart,
        };
        foreach (var j in jobs) d._jobs.Enqueue(j);
        d._totalBytes = d._jobs.Sum(j => j.Size);
        owner.AddChild(d);
        d.Show();
        Callable.From(d.NextJob).CallDeferred(); // never fails before the caller has the node
        return d;
    }

    public static string Size(long bytes) =>
        bytes < 1 << 20 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1048576.0:0.#} MB";

    private void Show() => _modal = Modal.Progress(_host, _title, null, Cancel, out _bar, out _status);

    private void NextJob()
    {
        if (!_jobs.TryDequeue(out var job))
        {
            End();
            _done();
            return;
        }
        _job = job;
        string part = job.Path + ".part";
        try { System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(job.Path)!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(e.Message); return; }
        _request = new HttpRequest { DownloadFile = part, DownloadChunkSize = 1 << 20, Timeout = 0 };
        AddChild(_request);
        _request.RequestCompleted += (result, code, _, _) =>
        {
            _request?.QueueFree();
            _request = null;
            if (result != (long)HttpRequest.Result.Success) Fail($"Error {(HttpRequest.Result)result}.");
            else if (code != 200) Fail($"HTTP {code}.");
            else
            {
                try
                {
                    if (!_keepPart) System.IO.File.Move(part, job.Path, overwrite: true);
                }
                catch (IOException e) { Fail(e.Message); return; }
                _doneBytes += job.Size;
                NextJob();
            }
        };
        if (_request.Request(job.Url, Headers) != Error.Ok) Fail("The request could not start.");
    }

    private void Fail(string why)
    {
        Abort();
        _failed(why);
    }

    private void Cancel()
    {
        _modal = null;
        Abort();
        _cancelled();
    }

    /// <summary>Stops the request and deletes what it left.</summary>
    private void Abort()
    {
        if (_request != null)
        {
            _request.CancelRequest();
            _request.QueueFree();
            _request = null;
        }
        if (_job != null)
            try { System.IO.File.Delete(_job.Path + ".part"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[download] {e.Message}"); }
        End();
    }

    private void End()
    {
        _job = null;
        if (_modal != null && IsInstanceValid(_modal)) _modal.CloseModal();
        _modal = null;
        SetProcess(false);
        QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_modal == null || !IsInstanceValid(_modal) || _modal.IsQueuedForDeletion())
        {
            if (Modal.Current == null && IsInstanceValid(_host)) Show();
            return;
        }
        _modal.KeepFocus();
        if (_request == null) return;
        long got = _doneBytes + _request.GetDownloadedBytes();
        _bar!.Value = _totalBytes > 0 ? (double)got / _totalBytes : 0;
        _status!.Text = $"{Size(got)} / {Size(_totalBytes)}";
    }

    public override void _ExitTree()
    {
        // the screen that asked is gone (the game quits): nothing half written stays
        if (_job != null) Abort();
    }
}
