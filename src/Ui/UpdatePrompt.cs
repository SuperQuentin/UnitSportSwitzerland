using Godot;
using UnitSport.Core;

namespace UnitSport.Ui;

/// <summary>
/// The update check (#532): once per session the title screen asks GitHub for the releases; when
/// the latest is newer than this build, <see cref="Available"/> holds its tag and the title shows an
/// "Update to" entry (#845). Pressing it calls <see cref="UpdateNow"/>, which asks nothing:
/// <list type="bullet">
/// <item>Delta update, when every release since this one has a delta for this platform and they
/// weigh less than the full archive (<see cref="UpdateInfo.DeltaChain"/>): the deltas are
/// downloaded, staged beside the install on a worker thread (<see cref="UpdatePackage.Staging"/>, every
/// hash checked), and <see cref="UpdateScript"/> swaps them in once the game quits, then restarts it.</item>
/// <item>Otherwise, or when patching fails: the full archive into the Downloads folder, to unpack by hand.</item>
/// </list>
/// A development build (no stamped <c>config/version</c>), an editor run (never patched) and a headless
/// run never look. <c>--fakeversion 0.0.1</c> pretends to be an old build, <c>--updatefeed URL</c> reads
/// another release list, <c>--updateaccept</c> answers yes to the failure questions (end-to-end checks).
/// </summary>
public partial class UpdatePrompt : Node
{
    private static readonly string[] Headers = { "User-Agent: UnitSportSwitzerland", "Accept: application/vnd.github+json" };

    private static bool _checked;
    /// <summary>The release list, kept once it holds a release newer than this build.</summary>
    private static List<UpdateInfo.Release>? _pending;

    /// <summary>Every release of the list once GitHub answered, newer than this build or not (the "What's new" notes, #1413).</summary>
    public static IReadOnlyList<UpdateInfo.Release>? Releases { get; private set; }
    /// <summary>Raised when <see cref="Releases"/> arrives.</summary>
    public static event Action? Listed;

    /// <summary>The newest release's tag when it is newer than this build, else null.</summary>
    public static string? Available { get; private set; }
    /// <summary>Raised with the tag when the check finds a newer release.</summary>
    public static event Action<string>? Found;

    /// <summary>The update that <see cref="UpdateNow"/> started stopped without restarting the game
    /// (failed, cancelled, or a full archive saved to unpack by hand).</summary>
    public event Action? Stopped;

    private TitleScreen _title = null!;
    private FileDownload? _download;
    private Modal? _progress;
    private Label? _status;
    private Task? _install;
    private UpdatePackage.Staging? _staging;

    public static string CurrentVersion =>
        CmdArgs.Value("--fakeversion") ?? (string)ProjectSettings.GetSetting("application/config/version", "");
    private static bool AutoAccept => CmdArgs.Has("--updateaccept");

    /// <summary>Starts the check from the title screen, once per session.</summary>
    public static UpdatePrompt? Attach(TitleScreen title)
    {
        // a phone cannot patch its own APK, and the releases page would offer it desktop builds (#63)
        if (DisplayServer.GetName() == "headless" || CurrentVersion.Length == 0 || Platform.IsMobile) return null;
        var p = new UpdatePrompt { Name = "UpdatePrompt", _title = title };
        title.AddChild(p);
        if (!_checked)
        {
            _checked = true;
            p.Check();
        }
        return p;
    }

    private void Check()
    {
        var http = new HttpRequest { Timeout = 10 };
        AddChild(http);
        http.RequestCompleted += (result, code, _, body) =>
        {
            http.QueueFree();
            if (result != (long)HttpRequest.Result.Success || code != 200)
            {
                GD.Print($"[update] no answer from GitHub (result {result}, HTTP {code})");
                return;
            }
            var releases = UpdateInfo.ParseList(body.GetStringFromUtf8()).ToList();
            Releases = releases;
            Listed?.Invoke();
            var latest = UpdateInfo.Latest(releases);
            if (latest == null || !UpdateInfo.IsNewer(latest.Tag, CurrentVersion)) return;
            GD.Print($"[update] {latest.Tag} is out (this build is v{CurrentVersion})");
            _pending = releases;
            Available = latest.Tag;
            Found?.Invoke(latest.Tag);
        };
        if (http.Request(CmdArgs.Value("--updatefeed") ?? UpdateInfo.ReleasesUrl, Headers) != Error.Ok) http.QueueFree();
    }

    /// <summary>Where the game is installed: the executable's folder, the .app bundle on macOS.</summary>
    private static string InstallRoot()
    {
        string exeDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(OS.GetExecutablePath()))!;
        return OS.GetName() == "macOS" ? System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "..")) : exeDir;
    }

    /// <summary>An exported build whose install folder we may write to; never the editor's own folder.</summary>
    private static bool CanPatch()
    {
        if (!OS.HasFeature("template")) return false;
        try
        {
            string probe = System.IO.Path.Combine(InstallRoot(), ".update-probe");
            System.IO.File.WriteAllText(probe, "");
            System.IO.File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A failure question; the update has stopped, so the title entry comes back.</summary>
    private void Fail(string title, string message, string okText, Action ok)
    {
        Stopped?.Invoke();
        Ask(title, message, okText, ok);
    }

    private void Ask(string title, string message, string okText, Action ok)
    {
        if (AutoAccept) { GD.Print($"[update] {title}: {okText} (--updateaccept)"); ok(); return; }
        Modal.Confirm(_title, title, message, okText, ok, cancelText: "Close");
    }

    /// <summary>Updates to <see cref="Available"/> without a question: a delta patch that restarts the
    /// game when it can, else the full archive into Downloads, else the release page.
    /// False when nothing was started (no release found, or only the page was opened).</summary>
    public bool UpdateNow()
    {
        if (_pending is not { } releases || _download != null || _install != null) return false;
        var latest = UpdateInfo.Latest(releases)!;
        var full = UpdateInfo.AssetFor(latest, OS.GetName());
        var chain = UpdateInfo.DeltaChain(releases, CurrentVersion, OS.GetName());
        long deltaBytes = chain?.Sum(c => c.Delta.Size) ?? long.MaxValue;
        GD.Print($"[update] updating to {latest.Tag}");

        if (chain != null && full != null && deltaBytes < full.Size * UpdateInfo.DeltaWorthIt && CanPatch())
            Patch(latest, chain, full);
        else if (full != null)
            DownloadFull(latest, full);
        else
        {
            OS.ShellOpen(latest.PageUrl);
            return false;
        }
        return true;
    }

    // ---- downloads

    private void Fetch(string title, IEnumerable<FileDownload.Job> jobs, Action done, Action<string> failed) =>
        _download = FileDownload.Start(this, _title, title, jobs,
            () => { _download = null; done(); },
            why => { _download = null; failed(why); },
            () => { _download = null; Stopped?.Invoke(); });

    public override void _Process(double delta)
    {
        if (_install != null && _staging != null && _status != null)
            _status.Text = $"{FileDownload.Size(_staging.Done)} written";
        if (_install is { IsCompleted: true } done) Installed(done);
    }

    // ---- full archive

    private void DownloadFull(UpdateInfo.Release release, UpdateInfo.Asset asset)
    {
        string dir = OS.GetSystemDir(OS.SystemDir.Downloads);
        if (dir.Length == 0 || !DirAccess.DirExistsAbsolute(dir)) dir = OS.GetUserDataDir();
        string file = System.IO.Path.Combine(dir, asset.Name);
        Fetch($"Downloading {release.Tag}", new[] { new FileDownload.Job(asset.Url, file, asset.Size) },
            () =>
            {
                Stopped?.Invoke();
                string mac = OS.GetName() == "macOS" ? " On a Mac, run xattr -cr UnitSportSwitzerland.app once before opening it." : "";
                Ask("Download complete",
                    $"{release.Tag} is saved as {file}. Quit this game, unpack the archive and play the new version.{mac}",
                    "Show file", () => OS.ShellShowInFileManager(file));
            },
            why => Fail("Download failed", $"{why} You can get {release.Tag} from the release page instead.",
                "Open release page", () => OS.ShellOpen(release.PageUrl)));
    }

    // ---- delta update

    private IReadOnlyList<(string From, string To, string File)> _steps = Array.Empty<(string, string, string)>();
    private UpdateInfo.Release? _target;
    private UpdateInfo.Asset? _full;

    private static string DeltaDir => System.IO.Path.Combine(OS.GetUserDataDir(), "updates");

    private void Patch(UpdateInfo.Release latest, IReadOnlyList<(string From, string To, UpdateInfo.Asset Delta)> chain, UpdateInfo.Asset full)
    {
        _target = latest; _full = full;
        _steps = chain.Select(c => (c.From, c.To, System.IO.Path.Combine(DeltaDir, c.Delta.Name))).ToList();
        Fetch($"Downloading {latest.Tag}", chain.Select(c => new FileDownload.Job(c.Delta.Url, System.IO.Path.Combine(DeltaDir, c.Delta.Name), c.Delta.Size)),
            Install, PatchFailed);
    }

    private void Install()
    {
        string root = InstallRoot();
        var steps = _steps;
        _progress = Modal.Progress(_title, $"Installing {_target!.Tag}", "Checking and staging the new files…", () => { }, out var bar, out var status);
        _status = status;
        bar.Visible = false;
        _install = Task.Run(() =>
        {
            _staging = new UpdatePackage.Staging(root);
            foreach (var (from, to, file) in steps)
            {
                using var f = System.IO.File.OpenRead(file);
                _staging.Apply(f, from, to);
            }
            _staging.Finish();
        });
    }

    private void Installed(Task task)
    {
        _install = null;
        _progress?.CloseModal(); _progress = null;
        try { System.IO.Directory.Delete(DeltaDir, true); } catch (IOException) { }
        if (task.Exception?.InnerException is { } e)
        {
            GD.PushWarning($"[update] patching failed: {e.Message}");
            if (_staging != null) try { System.IO.Directory.Delete(_staging.Dir, true); } catch (IOException) { }
            _staging = null;
            PatchFailed(e.Message);
            return;
        }
        GD.Print($"[update] {_target!.Tag} staged in {_staging!.Dir}");
        Swap();
    }

    /// <summary>Starts the swap script, which waits for this process to end and restarts the game; then quits.</summary>
    private void Swap()
    {
        bool windows = OS.GetName() == "Windows";
        string script = System.IO.Path.Combine(_staging!.Dir, UpdateScript.FileName(windows));
        System.IO.File.WriteAllText(script, UpdateScript.Text(windows, OS.GetProcessId(), InstallRoot(),
            System.IO.Path.GetFullPath(OS.GetExecutablePath())), new System.Text.UTF8Encoding(windows));
        var (program, args) = UpdateScript.Command(windows, script);
        int pid = OS.CreateProcess(program, args);
        GD.Print($"[update] swap script {script}: pid {pid}");
        if (pid <= 0) { PatchFailed("The installer script could not start."); return; }
        _title.Shell.Quit();
    }

    private void PatchFailed(string why)
    {
        if (_target is not { } release) return;
        if (_full is { } full)
            Fail("Update failed", $"{why} Download the full {release.Tag} instead ({FileDownload.Size(full.Size)})?",
                "Download", () => DownloadFull(release, full));
        else
            Fail("Update failed", why, "Open release page", () => OS.ShellOpen(release.PageUrl));
    }
}
