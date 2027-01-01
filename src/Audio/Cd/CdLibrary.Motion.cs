using System.Collections.Concurrent;
using System.Diagnostics;
using Godot;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;

namespace UnitSport.Audio.Cd;

/// <summary>
/// The tracked performance of a CD (<see cref="MotionTrack"/>, <c>docs/notes/concert/tracked-performance.md</c>): <c>&lt;id&gt;.motion</c>
/// beside its Ogg, made from a video by <c>tools/video-track.py</c> on a worker, one at a time, and listed in <see cref="CdInfo.Motion"/>.
/// </summary>
public partial class CdLibrary
{
    /// <summary>Most videos one track is made from.</summary>
    public const int MaxTrackInputs = CdLimits.TrackInputs;
    private static readonly TimeSpan TrackTimeout = TimeSpan.FromHours(1);

    private readonly ConcurrentQueue<(long Peer, string Text, bool Loud)> _trackSaid = new();
    private readonly ConcurrentQueue<(long Peer, int Id, byte[]? File, TrackVideo[] Videos, string Why)> _tracked = new();
    private bool _tracking;
    private int _trackingId;
    private CancellationTokenSource? _trackStop;
    private volatile Tuple<int, string>? _trackStep;

    /// <summary>What the tracker is doing, for who asked (0: this process); <c>loud</c> for a line worth the chat, not every percent.</summary>
    public event Action<long, string, bool>? TrackSaid;

    /// <summary>The tracker's last line here, empty when it is not running.</summary>
    public string TrackStatus { get; private set; } = "";

    /// <summary>Whether a video is being tracked here.</summary>
    internal bool Tracking => _tracking;

    /// <summary>How far the running job is and the tracker's words for it.</summary>
    internal (int Percent, string Step) TrackProgress => _trackStep is { } s ? (s.Item1, s.Item2) : (0, "");

    /// <summary>The job of a CD ended on the main thread: its performance attached, or stopped, or failed with why in a player's words.</summary>
    internal event Action<int, bool, bool, string>? TrackEnded;

    /// <summary>Stops the running job of a CD: its process tree ends, its folder goes, the song keeps what it had. False when none runs for it.</summary>
    internal bool StopTracking(int cdId)
    {
        if (!_tracking || _trackingId != cdId || _trackStop == null) return false;
        _trackStop.Cancel();
        return true;
    }

    /// <summary><c>--trackscript &lt;file&gt;</c> (checks, the command line only, never an export): a stand-in for the tracker, run by any Python.</summary>
    private static string? StandIn => OS.HasFeature("template") || CmdArgs.Value("--trackscript", notFlag: true) is not { } s || !File.Exists(s) ? null : Path.GetFullPath(s);

    /// <summary>Why no video can be tracked on this machine, or null when one can. The first answer takes a moment (Python starts).</summary>
    internal static string? TrackerMissing() =>
        TrackerScript() == null ? "this server has no video tracker (bin/video-track.py)."
        : PythonCommand() == null ? "this server has no Python with mediapipe, opencv, numpy and Pillow." : null;

    /// <summary>A CD's motion file, whether or not it is there.</summary>
    internal static string MotionPath(string directory, int id) => Path.Combine(directory, $"{id}.motion");

    private static string DirectoryOf(int id) => id < 0 ? PersonalDirectory : Directory;

    /// <summary>
    /// Starts tracking <paramref name="inputs"/> (links; <paramref name="localFiles"/> also files of this machine) for a CD of this library, or says why
    /// not. <paramref name="peer"/> 0 is this process. Owner of the library only; the permission is a burn's.
    /// </summary>
    public bool TryTrack(long peer, int cdId, string[] inputs, bool localFiles, out string refusal)
    {
        if (!CanTrack(peer, cdId, inputs, localFiles, out var given, out refusal)) return false;
        if (_tracking) { refusal = "A video is being tracked already; try again when it is done."; return false; }
        _tracking = true;
        _trackingId = cdId;
        _trackStep = null;
        _trackStop?.Dispose();
        _trackStop = CancellationTokenSource.CreateLinkedTokenSource(_backfillStop.Token);
        string ogg = Path.Combine(DirectoryOf(cdId), $"{cdId}.ogg");
        var stop = _trackStop.Token;
        GD.Print($"[cd] tracking {given.Length} video(s) for CD {cdId}, asked by peer {peer}");
        Task.Run(async () =>
        {
            byte[]? file = null;
            string why = "";
            var heard = new Dictionary<int, (bool Used, string Title, string Why)>();
            try { (file, why) = await RunTracker(given, ogg, peer, heard, stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { Say(peer, "Tracking stopped.", true); }
            catch (OperationCanceledException) { why = "It took too long."; Say(peer, $"Tracking failed: {why}", true); }
            catch (Exception e) { why = "The tracker could not be run."; Say(peer, $"Tracking failed: {e.Message}", true); }
            // links only: a file's path stays on this machine
            var videos = Enumerable.Range(0, given.Length).Where(i => SongLink.Allowed(given[i]))
                .Select(i => heard.TryGetValue(i, out var v) ? new TrackVideo(SongLink.Short(given[i]), v.Title, v.Used, v.Why) : new TrackVideo(SongLink.Short(given[i]), "", true, ""))
                .ToArray();
            _tracked.Enqueue((peer, cdId, file, videos, why));
        });
        return true;
    }

    /// <summary>Whether <see cref="TryTrack"/> would take these, the one job at a time aside; <paramref name="given"/> the inputs as it runs them.</summary>
    internal bool CanTrack(long peer, int cdId, string[] inputs, bool localFiles, out string[] given, out string refusal)
    {
        given = Array.Empty<string>();
        refusal = "";
        if (cdId >= 0 && !Owns) refusal = "Only the server tracks a video for its CDs.";
        else if (peer != 0 && MayBurn is { } may && !may(peer)) refusal = "You may not burn CDs on this server.";
        else if (Find(cdId) is not { } cd || !File.Exists(Path.Combine(DirectoryOf(cdId), $"{cdId}.ogg"))) refusal = $"No CD {cdId} here.";
        else if (inputs.Length is 0 or > MaxTrackInputs) refusal = $"One to {MaxTrackInputs} videos.";
        if (refusal.Length > 0) return false;
        given = new string[inputs.Length];
        for (int i = 0; i < inputs.Length; i++)
        {
            if (SongLink.Allowed(inputs[i])) given[i] = inputs[i];
            else if (localFiles && File.Exists(inputs[i])) given[i] = Path.GetFullPath(inputs[i]);
            else
            {
                refusal = localFiles ? $"'{inputs[i]}' is neither a YouTube link nor a file here." : "Only YouTube links can be tracked.";
                return false;
            }
        }
        return true;
    }

    private void Say(long peer, string text, bool loud) => _trackSaid.Enqueue((peer, text, loud));

    /// <summary>
    /// The one place that runs <c>tools/video-track.py</c> (worker thread): the inputs in, the file's bytes out, null with a line said and why when it
    /// cannot; <paramref name="heard"/> gets what it says of each input.
    /// It works in a folder of its own, deleted afterwards whatever came of it: no video is ever kept.
    /// </summary>
    private async Task<(byte[]? File, string Why)> RunTracker(string[] inputs, string ogg, long peer,
        Dictionary<int, (bool Used, string Title, string Why)> heard, CancellationToken stop)
    {
        if (TrackerScript() is not { } script || PythonCommand() is not { } python)
        {
            string missing = TrackerMissing() ?? "the tracker did not start.";
            Say(peer, $"Tracking failed: {missing}", true);
            return (null, missing);
        }
        string temp = Path.Combine(Path.GetTempPath(), $"unitsport-track-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(temp);
        try
        {
            string made = Path.Combine(temp, "out.motion");
            var args = new List<string> { script };
            args.AddRange(inputs);
            args.AddRange(new[] { "--song", ogg, "--out", made });
            int last = -1;
            Say(peer, "Tracking the video: this takes a few minutes.", true);
            int code = await CdBurner.RunAsync(python, args.ToArray(), line =>
            {
                if (line.StartsWith("microphone:", StringComparison.Ordinal)) GD.Print($"[cd] {line}");   // hand microphone or headset
                if (CdMotion.TryVideo(line, out int index, out bool used, out string title, out string why)) { heard[index] = (used, title, why); return; }
                if (!CdMotion.TryProgress(line, out int percent, out string text)) return;
                _trackStep = Tuple.Create(percent, text);
                if (percent == last) return;
                bool loud = percent / 25 != last / 25 || last < 0;
                last = percent;
                Say(peer, $"Tracking {percent} %{(text.Length > 0 ? $": {text}" : "")}", loud);
            }, null, stop, TrackTimeout, start =>
            {
                start.WorkingDirectory = temp;
                BundledTools.AddToPath(start.Environment);   // its yt-dlp and ffmpeg are the shipped ones
                start.Environment["TMP"] = start.Environment["TEMP"] = start.Environment["TMPDIR"] = temp;
                start.Environment["PYTHONUNBUFFERED"] = "1";
                start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";   // nothing new in a release's bin/
                start.Environment["PYTHONIOENCODING"] = "utf-8";
            }, belowNormal: true);
            if (code != 0 || !File.Exists(made))
            {
                Say(peer, "The video could not be tracked (the server's log says why).", true);
                string left = heard.OrderBy(h => h.Key).Select(h => h.Value).FirstOrDefault(v => !v.Used && v.Why.Length > 0).Why;
                return (null, left ?? "The video could not be tracked.");
            }
            if (new FileInfo(made).Length > CdMotion.MaxBytes) { Say(peer, "The tracked file is too big.", true); return (null, "The tracked file is too big."); }
            return (await File.ReadAllBytesAsync(made, stop), "");
        }
        finally
        {
            // a child of a stopped run may hold a file a moment longer
            for (int tries = 0; ; tries++)
            {
                try { System.IO.Directory.Delete(temp, recursive: true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (tries >= 10) { GD.PushWarning($"[cd] could not delete {temp}: {e.Message}"); break; }
                    await Task.Delay(200, CancellationToken.None);
                }
            }
        }
    }

    /// <summary>The script beside the game's other tools in an export, or the project's own.</summary>
    private static string? TrackerScript()
    {
        if (StandIn is { } standIn) return standIn;
        string bin = Path.Combine(Path.GetDirectoryName(System.Environment.ProcessPath) ?? "", "bin", "video-track.py");
        if (File.Exists(bin)) return bin;
        if (OS.HasFeature("template")) return null;
        string dev = Path.Combine(ProjectSettings.GlobalizePath("res://"), "tools", "video-track.py");
        return File.Exists(dev) ? dev : null;
    }

    /// <summary>Where <c>tools/deploy/get-video-tracker.sh</c> puts a Python of the tracker's own (<c>user://tracker</c>): tried first.</summary>
    private static string OwnPython => Path.Combine(OS.GetUserDataDir(), "tracker", OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");

    private static string? _python;

    /// <summary>A Python that has what the tracker imports, or null; one found is remembered.</summary>
    private static string? PythonCommand()
    {
        if (_python != null) return _python;
        // finding the modules is quick, importing them takes seconds
        string ask = StandIn != null ? "import sys" : "import sys, importlib.util as u; sys.exit(0 if all(u.find_spec(m) for m in ('mediapipe', 'cv2', 'numpy', 'PIL')) else 3)";
        foreach (string name in new[] { OwnPython, "python", "python3" })
        {
            try
            {
                var start = new ProcessStartInfo(name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add(ask);
                using var p = Process.Start(start);
                if (p == null) continue;
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                // the Windows Store's stand-in starts too, and is no Python
                if (p.WaitForExit(5000) && p.ExitCode == 0) return _python = name;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        return null;
    }

    private void ProcessMotion()
    {
        while (_trackSaid.TryDequeue(out var s))
        {
            TrackStatus = s.Text;
            Report(s.Peer, s.Text);   // every percent: the desk's bar
            if (s.Loud) GD.Print($"[cd] {s.Text}");
            TrackSaid?.Invoke(s.Peer, s.Text, s.Loud);
        }
        while (_tracked.TryDequeue(out var t))
        {
            bool stopped = _trackStop?.IsCancellationRequested == true, ok = false;
            _tracking = false;
            _trackStep = null;
            TrackStatus = "";
            string why = t.Why;
            if (!stopped && t.File != null)
            {
                // joined a server meanwhile: its CD of that id is another song (#2126)
                string said;
                if (t.Id >= 0 && !Owns) said = why = "The tracked performance was dropped: this game joined a server meanwhile.";
                else if (AttachMotion(t.Id, t.File, t.Videos) is { } m)
                {
                    ok = true;
                    said = $"Tracked \"{Find(t.Id)?.Title}\": {m.Describe()}. '/concert cue dance|lips|stage tracked' uses it.";
                }
                else said = why = "The tracker's file could not be used.";
                GD.Print($"[cd] {said}");
                Report(t.Peer, said);
                TrackSaid?.Invoke(t.Peer, said, true);
            }
            TrackEnded?.Invoke(t.Id, ok, stopped, why);
        }
    }

    /// <summary>Main thread, the library's owner: puts a motion file on a CD, in its folder and its list entry, and tells every client. Null when it is no track or there is no such CD.
    /// <paramref name="videos"/>: the links of the run that made it, in place of the CD's (null: they stay).</summary>
    internal CdMotion? AttachMotion(int id, byte[] file, TrackVideo[]? videos = null)
    {
        if (Find(id) is not { } cd || CdMotion.Of(file) is not { } motion) return null;
        string path = MotionPath(DirectoryOf(id), id);
        try
        {
            File.WriteAllBytes(path + ".part", file);
            File.Move(path + ".part", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[cd] could not write {path}: {e.Message}");
            return null;
        }
        Store(cd with { Motion = motion, Videos = videos ?? cd.Videos }, id < 0);
        GD.Print($"[cd] CD {id} has a tracked performance: {motion.Describe()}");
        return motion;
    }

    /// <summary>Takes a CD's tracked performance off it and deletes the file; false when it has none.</summary>
    internal bool RemoveMotion(int id)
    {
        if (id >= 0 && !Owns || Find(id) is not { Motion: not null } cd) return false;
        try { File.Delete(MotionPath(DirectoryOf(id), id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[cd] could not delete the motion file of CD {id}: {e.Message}"); }
        Store(cd with { Motion = null }, id < 0);
        return true;
    }

    /// <summary><c>--motionfixture</c>: a check's own fixture CDs (never a player's) get the made-up track (<see cref="MotionTrack.Synth"/>), or the <c>.motion</c> file named after it.</summary>
    private void GiveFixtureMotion()
    {
        if (!Owns || !CmdArgs.Has("--motionfixture")) return;
        foreach (var cd in _all.Values.Where(c => IsFixture(c) && c.Motion == null).ToList())
            AttachMotion(cd.Id, CmdArgs.Value("--motionfixture", notFlag: true) is { } file && File.Exists(file) ? File.ReadAllBytes(file) : MotionTrack.Synth(cd.Duration));
    }
}
