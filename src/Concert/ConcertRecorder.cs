using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Concert;

/// <summary>
/// The program (the camera on air) and the concert's own sound into an MP4 (#2833,
/// <c>docs/notes/concert/record.md</c>), owned by <see cref="ConcertBroadcast"/>: client only, nothing on the wire.
/// Picture: the program viewport at 720p or 1080p, read back off the GPU without waiting for it, piped raw to
/// ffmpeg at a constant 30 fps. Sound: a clean feed (#2886), the song on the PA played once more straight from its CD on the
/// song's own clock, into a bus nobody hears: no room, distance, crowd, voices or volume of mine. Both on one wall-clock timeline:
/// a slot with no picture repeats the last one, a hole in the sound is silence, so a freeze never shifts them apart.
/// ffmpeg writes <c>&lt;name&gt;.video.mkv</c> and the game <c>&lt;name&gt;.sound.wav</c>; Stop joins them into the MP4.
/// </summary>
public sealed class ConcertRecorder
{
    /// <summary>The bus the clean feed plays on, silent to the player: the recorder captures it before its volume.</summary>
    public const string FeedBus = "ConcertFeed";

    /// <summary>A recording stops by itself after this long.</summary>
    public const double MaxSeconds = 3600;

    private const long MinFreeBytes = 1L << 30;
    private const int MixBlock = 512;
    private static readonly Vector2I Idle = new(1280, 720);

    public static string Directory => ProjectSettings.GlobalizePath("user://concert/recordings");

    /// <summary>A recording is running.</summary>
    public bool Recording => _on;
    /// <summary>Its last file is still being written: another cannot start yet.</summary>
    public bool Finishing => _finishing is { IsCompleted: false };
    public double Seconds => _on ? RealClock.Now - _start : 0;
    /// <summary>The last finished file, or null when the last recording failed (checks).</summary>
    public string? LastFile { get; private set; }
    /// <summary>Readbacks taken and frames the writer had no room for (checks).</summary>
    public int Taken { get; private set; }
    public int Dropped { get; private set; }
    /// <summary>Samples of silence put into the sound where the bus gave none (checks).</summary>
    public long Padded { get; private set; }
    public string LastEncoder { get; private set; } = "";
    public bool Async { get; private set; }

    private bool _on;
    /// <summary>Readbacks the GPU still owes: the game must not end before they come (they call into .NET, gone by then).</summary>
    private int _asked;
    private Task? _finishing;
    private Action<string>? _say;
    private double _start, _noRig, _diskAt, _drainAt;
    private int _slot, _height;
    private Vector2I _size;
    private string _mp4 = "", _video = "", _wav = "";

    private Process? _ffmpeg;
    private Channel<(byte[] Data, int Slot)>? _queue;
    private Task? _writer;
    private volatile int _total;
    private volatile string? _pipeError;
    private readonly System.Text.StringBuilder _log = new();

    private FileStream? _sound;
    private AudioEffectCapture? _capture;
    private AudioStreamPlayer? _feed;
    private int _feedCd;
    private bool _feedStems;
    private double _feedSought;
    private long _samples;
    private float _gain = 1;
    private int _rate, _pairs;
    private short[] _mixed = [];
    private static readonly byte[] Silence = new byte[64 * 1024];

    private static string? _encoders;
    private static readonly bool ForceGetImage = CmdArgs.Has("--concertrecordgetimage");

    /// <summary>Starts; the line to tell the player, whether it started or not. <paramref name="say"/> gets what comes later.</summary>
    public string Start(ConcertRig? rig, string? name, int height, Action<string>? say)
    {
        if (_on) return $"Already recording ({Clock(Seconds)}): '/concert record stop' first.";
        if (Finishing) return "The last recording is still being written: try again in a moment.";
        if (rig?.Cameras == null) return "No concert here to record.";
        if (DisplayServer.GetName() == "headless") return "Nothing is drawn in a headless run: nothing to record.";
        if (_encoders is not { Length: > 0 }) _encoders = BundledTools.FfmpegEncoders();
        if (_encoders.Length == 0) return $"Cannot record: ffmpeg does not run ({BundledTools.Resolve("ffmpeg")}).";
        if (RecordPlan.Encoder(_encoders, height) is not { } codec) return "Cannot record: this ffmpeg has no H.264 encoder (libx264 or libopenh264).";

        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            if (FreeBytes() < MinFreeBytes) return "Cannot record: less than 1 GB free on the disk.";
            string wanted = name ?? $"{rig.Event.Artist}_{DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}";
            string free = RecordPlan.FreeName(RecordPlan.SafeName(wanted), n => Paths(n) is var p && (File.Exists(p.Mp4) || File.Exists(p.Video) || File.Exists(p.Wav)));
            (_mp4, _video, _wav) = Paths(free);
            _height = height;
            _size = new Vector2I(height * 16 / 9, height);
            _sound = new FileStream(_wav, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read, 1 << 16);
            _rate = (int)AudioServer.GetMixRate();
            _sound.Write(RecordPlan.WavHeader(_rate));
            StartEncoder(codec);
        }
        catch (Exception e)
        {
            _sound?.Dispose();
            _sound = null;
            TryDelete(_wav);
            return $"Cannot record: {e.Message}";
        }

        Capture(true);
        _feed = new AudioStreamPlayer { Name = "RecordFeed", Bus = FeedBus };
        _feedCd = 0;
        _feedStems = false;
        ConcertBroadcast.Instance!.AddChild(_feed);
        _say = say;
        _on = true;
        _start = _drainAt = _diskAt = RealClock.Now;
        ConcertCameras.FeedPhase = _start;   // one program picture a slot (#3115)
        _noRig = 0;
        _slot = -1;
        _samples = 0;
        _gain = 1;
        Taken = Dropped = 0;
        Padded = 0;
        ConcertCameras.ProgramWanted++;
        LastEncoder = codec[1];
        GD.Print($"[concert] recording {_size.X}x{_size.Y} at {RecordPlan.Fps} fps ({codec[1]}) -> {_mp4}");
        return $"Recording the program at {height}p: '/concert record stop' to end it.";
    }

    private static (string Mp4, string Video, string Wav) Paths(string name)
    {
        string stem = Path.Combine(Directory, name);
        return (stem + ".mp4", stem + ".video.mkv", stem + ".sound.wav");
    }

    private static long FreeBytes()
    {
        using var dir = DirAccess.Open(Directory);
        return dir == null ? long.MaxValue : (long)dir.GetSpaceLeft();
    }

    private static string Clock(double s) => $"{(int)s / 60}:{(int)s % 60:00}";

    private void StartEncoder(string[] codec)
    {
        var start = new ProcessStartInfo(BundledTools.Resolve("ffmpeg")) { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in (string[])["-hide_banner", "-loglevel", "error", "-y",
                     "-f", "rawvideo", "-pixel_format", "rgba", "-video_size", $"{_size.X}x{_size.Y}", "-framerate", "30", "-i", "-",
                     "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,setparams=color_primaries=bt709:color_trc=bt709:colorspace=bt709:range=tv",
                     .. codec, "-g", "60", _video])
            start.ArgumentList.Add(a);
        var ffmpeg = Process.Start(start) ?? throw new IOException("ffmpeg did not start");
        _ffmpeg = ffmpeg;
        lock (_log) _log.Clear();
        ffmpeg.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.AppendLine(e.Data); };
        ffmpeg.BeginErrorReadLine();

        // a few frames only (8 MB each at 1080p): an encoder that falls behind drops them, their slots repeat
        _queue = Channel.CreateBounded<(byte[], int)>(new BoundedChannelOptions(12) { SingleReader = true, SingleWriter = true });
        _total = 0;
        _pipeError = null;
        var reader = _queue.Reader;
        var stdin = ffmpeg.StandardInput.BaseStream;
        _writer = Task.Run(async () =>
        {
            byte[]? last = null;
            int written = 0;
            try
            {
                await foreach (var (data, slot) in reader.ReadAllAsync().ConfigureAwait(false))
                {
                    for (; written < slot; written++) stdin.Write(last ?? data);
                    if (written == slot) { stdin.Write(data); written++; }
                    last = data;
                }
                for (; last != null && written < _total; written++) stdin.Write(last);
                stdin.Flush();
            }
            catch (Exception e) { _pipeError = e.Message; }
            finally { try { stdin.Close(); } catch (Exception) { } }
        });
    }

    // ---- every frame ------------------------------------------------------------------------------------

    /// <summary>Once a frame from <see cref="ConcertBroadcast"/>, with the rig there is now (a set hosted builds a new one).</summary>
    public void Step(ConcertRig? rig, double delta)
    {
        if (!_on) return;
        double now = RealClock.Now;
        if (_pipeError != null) { Stop("ffmpeg stopped taking pictures"); return; }
        if (now - _start >= MaxSeconds) { Stop("60 minutes are up"); return; }
        if (now - _diskAt > 5)
        {
            _diskAt = now;
            if (FreeBytes() < MinFreeBytes) { Stop("less than 1 GB is left on the disk"); return; }
        }
        if (now - _drainAt >= 0.1)
        {
            _drainAt = now;
            try { Drain(RecordPlan.Slot(now - _start)); }
            catch (IOException e) { Stop($"the sound cannot be written ({e.Message})"); return; }
        }
        if (rig?.Music is { } music) Feed(music, now);   // no rig for a moment: the feed plays on
        if (rig?.Cameras is not { } cams)
        {
            _noRig += delta;
            if (_noRig > 3) Stop("the concert is over");
            return;
        }
        _noRig = 0;
        if (cams.ProgramSize != _size)
        {
            cams.ProgramSize = _size;   // read once it is drawn again
            return;
        }
        double drawn = cams.ProgramDrawnAt;
        if (drawn < _start) return;   // nothing drawn since the start
        int slot = RecordPlan.Slot(drawn - _start);
        if (slot <= _slot) return;
        _slot = slot;
        Read(cams, slot);
    }

    private void Read(ConcertCameras cams, int slot)
    {
        var queue = _queue!;
        int bytes = _size.X * _size.Y * 4;
        var texture = cams.ProgramTexture;
        if (!ForceGetImage && RenderingServer.GetRenderingDevice() is { } rd)
        {
            var rid = RenderingServer.TextureGetRdTexture(texture.GetRid());
            if (rid.IsValid && rd.TextureGetFormat(rid).Format is RenderingDevice.DataFormat.R8G8B8A8Unorm or RenderingDevice.DataFormat.R8G8B8A8Srgb
                && rd.TextureGetDataAsync(rid, 0, Callable.From<byte[]>(data => { _asked--; Accept(queue, data, slot, bytes); })) == Error.Ok)
            {
                _asked++;
                Async = true;
                return;
            }
        }
        // no RenderingDevice (the Compatibility renderer) or another format: the waiting readback, as NDI does
        Async = false;
        if (texture.GetImage() is not { } image) return;
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        Accept(queue, image.GetData(), slot, bytes);
    }

    private void Accept(Channel<(byte[], int)> queue, byte[] data, int slot, int bytes)
    {
        if (queue != _queue || !_on || data.Length != bytes) return;   // a late one of an ended recording
        if (queue.Writer.TryWrite((data, slot))) Taken++;
        else Dropped++;
    }

    // ---- the sound --------------------------------------------------------------------------------------

    /// <summary>The clean feed's bus, made on the first call; its volume is down, a capture on it hears it all the same.</summary>
    public static int EnsureFeedBus()
    {
        int bus = AudioServer.GetBusIndex(FeedBus);
        if (bus >= 0) return bus;
        AudioServer.AddBus();
        bus = AudioServer.BusCount - 1;
        AudioServer.SetBusName(bus, FeedBus);
        AudioServer.SetBusVolumeDb(bus, -80f);
        return bus;
    }

    /// <summary>
    /// The song on the PA, straight from the CD a hang has loaded (its voice/music mix with it), at full level and on the
    /// song's clock: what is mixed now is what the lights show now. Silent when the PA is off or between two songs.
    /// </summary>
    private void Feed(ConcertMusic music, double now)
    {
        if (_feed == null) return;
        foreach (var s in music.Speakers)
        {
            if (!s.On || s.CdId == 0 || s.LoadedCd != s.CdId) continue;
            // the same CD loaded again by a rig built again plays on; stems carry their levels in the stream, so theirs is taken
            if (s.LoadedCd == _feedCd && s.LoadedStems == _feedStems && (!_feedStems || s.Stream == _feed.Stream)) break;
            _feed.Stream = s.Stream;   // stops it
            (_feedCd, _feedStems) = (s.LoadedCd, s.LoadedStems);
            break;
        }
        double at = ClockSync.ServerNow - music.SongStartedAt;
        if (music.Song?.Id != _feedCd || _feed.Stream is not { } cd || !music.Speakers.Any(s => s.On) || at < 0 || at >= cd.GetLength() - 0.1)
        {
            if (_feed.Playing) _feed.Stop();
            return;
        }
        bool off = _feed.Playing && now - _feedSought > 1 && Math.Abs(_feed.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - at) > 0.08;
        if (_feed.Playing && !off) return;
        _feed.Play((float)at);
        _feedSought = now;
    }

    private void Capture(bool on)
    {
        if (on)
        {
            int bus = EnsureFeedBus();
            _pairs = 1 + (int)AudioServer.GetSpeakerMode();
            // ten seconds: a long freeze of the main thread loses nothing
            _capture = new AudioEffectCapture { BufferLength = 10f * _pairs };
            AudioServer.AddBusEffect(bus, _capture);
            return;
        }
        int feed = AudioServer.GetBusIndex(FeedBus);
        for (int i = feed < 0 ? -1 : AudioServer.GetBusEffectCount(feed) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(feed, i) == _capture) AudioServer.RemoveBusEffect(feed, i);
        _capture = null;
    }

    /// <summary>Appends what the feed's bus has mixed since the last call, kept level with the picture's timeline.</summary>
    private void Drain(int slots)
    {
        if (_sound == null || _capture == null) return;
        int n = _capture.GetFramesAvailable();
        n -= n % (MixBlock * _pairs);
        var a = n > 0 ? _capture.GetBuffer(n) : [];
        n = RecordPlan.Downmix(a, _pairs, MixBlock);
        // a surround capture that overflowed lost its place in the rounds: fresh ones start on one
        bool realign = _pairs > 1 && _capture.GetDiscardedFrames() > 0;
        long due = (long)slots * _rate / RecordPlan.Fps;
        var (silence, skip) = RecordPlan.Align(_samples, n, due, _rate * 3 / 20);
        if (silence > 0 || skip > 0) GD.Print(FormattableString.Invariant($"[concert] recording at {slots / (double)RecordPlan.Fps:F1} s: {silence * 1000 / _rate} ms of silence put in, {skip * 1000 / _rate} ms left out ({_capture.GetDiscardedFrames()} lost by the capture)"));
        Padded += silence;
        Pad(silence);
        n -= skip;
        if (realign) { Capture(false); Capture(true); }
        if (n <= 0) return;
        if (_mixed.Length < n * 2) _mixed = new short[n * 2];
        RecordPlan.Mix(a.AsSpan(skip, n), _mixed, ref _gain);
        _sound.Write(MemoryMarshal.AsBytes(_mixed.AsSpan(0, n * 2)));
        _samples += n;
    }

    private void Pad(long samples)
    {
        for (long left = samples * 4; left > 0; left -= Silence.Length) _sound!.Write(Silence, 0, (int)Math.Min(left, Silence.Length));
        _samples += samples;
    }

    // ---- the end ----------------------------------------------------------------------------------------

    /// <summary>
    /// Ends the recording; the file is finished off the main thread and then told. <paramref name="closing"/>: the world or
    /// the game is going away, so wait here (a bounded time; ffmpeg finishes by itself past it, the temps stay).
    /// </summary>
    public string Stop(string? why = null, bool closing = false)
    {
        // a readback comes when its frame's turn comes round again: draw the few frames it takes
        if (closing) for (int i = 0; i < 6 && _asked > 0; i++) RenderingServer.ForceDraw(false);
        if (!_on)
        {
            if (closing) _finishing?.Wait(15_000);
            return "Not recording.";
        }
        double seconds = RealClock.Now - _start;
        int slots = Math.Max(1, RecordPlan.Slot(seconds));
        long end = (long)slots * _rate / RecordPlan.Fps;
        try
        {
            Drain(slots);
            if (_samples < end) Pad(end - _samples);
            var sound = _sound!;
            sound.SetLength(44 + end * 4);
            sound.Position = 0;
            sound.Write(RecordPlan.WavHeader(_rate, end * 4));
            sound.Dispose();
        }
        catch (Exception e) { GD.PushWarning($"[concert] the recording's sound: {e.Message}"); _sound?.Dispose(); }
        _sound = null;
        Capture(false);
        _feed?.QueueFree();
        _feed = null;
        _on = false;
        ConcertCameras.ProgramWanted--;
        foreach (var rig in ConcertRig.Live.Values)
            if (GodotObject.IsInstanceValid(rig) && rig.Cameras != null) rig.Cameras.ProgramSize = Idle;
        _total = slots;
        _queue!.Writer.TryComplete();

        var (ffmpeg, writer, mp4, video, wav, say) = (_ffmpeg!, _writer!, _mp4, _video, _wav, _say);
        int taken = Taken, dropped = Dropped;
        _ffmpeg = null;
        _queue = null;
        _writer = null;
        LastFile = null;
        bool quiet = false;
        if (why != null && !closing) say?.Invoke($"Recording stopped: {why}.");
        _finishing = Task.Run(() =>
        {
            string? error = Join(ffmpeg, writer, video, wav, mp4);
            string message = error == null
                ? string.Create(CultureInfo.InvariantCulture, $"Recording saved: {mp4} ({Clock(slots / (double)RecordPlan.Fps)}, {new FileInfo(mp4).Length / 1048576.0:F0} MB)")
                : $"Recording failed: {error} The pieces are kept: {video} and {wav}";
            GD.Print($"[concert] {message} [{taken} pictures for {slots} frames, {dropped} dropped]");
            if (error == null) LastFile = mp4;
            if (!Volatile.Read(ref quiet)) Callable.From(() => { if (!Volatile.Read(ref quiet)) say?.Invoke(message); }).CallDeferred();
        });
        if (closing)
        {
            Volatile.Write(ref quiet, true);   // the chat is going away too
            if (!_finishing.Wait(15_000)) GD.Print($"[concert] the recording is not finished; its pieces are {video} and {wav}");
        }
        return $"Stopped after {Clock(seconds)}: writing the file...";
    }

    /// <summary>Off the main thread: ffmpeg's video ends, then picture and sound go into the MP4; null when it worked, else why not.</summary>
    private string? Join(Process ffmpeg, Task writer, string video, string wav, string mp4)
    {
        try
        {
            using (ffmpeg)
            {
                if (!writer.Wait(120_000) || !ffmpeg.WaitForExit(120_000)) { ffmpeg.Kill(true); return "the video encoder did not finish."; }
                ffmpeg.WaitForExit();
                if (ffmpeg.ExitCode != 0 || _pipeError != null) { lock (_log) return $"the video encoder failed: {_pipeError} {_log.ToString().Trim()}"; }
            }
            var start = new ProcessStartInfo(BundledTools.Resolve("ffmpeg")) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in (string[])["-hide_banner", "-loglevel", "error", "-n", "-i", video, "-i", wav,
                         "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy", "-video_track_timescale", "30000", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", mp4])
                start.ArgumentList.Add(a);
            using var mux = Process.Start(start);
            if (mux == null) return "ffmpeg did not start.";
            var err = mux.StandardError.ReadToEndAsync();
            if (!mux.WaitForExit(300_000)) { mux.Kill(true); return "joining picture and sound did not finish."; }
            if (mux.ExitCode != 0 || !File.Exists(mp4)) return $"joining picture and sound failed: {err.Result.Trim()}";
            TryDelete(video);
            TryDelete(wav);
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception) { }   // a leftover temp is harmless
    }
}
