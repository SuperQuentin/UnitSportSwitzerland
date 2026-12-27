using System.Collections.Concurrent;
using Godot;
using UnitSport.Audio.Cd.Lyrics;

namespace UnitSport.Audio.Cd;

/// <summary>
/// The lyric queue (#2552): a CD whose vocal is analysed has its words transcribed and scored on a worker, one at a
/// time and only when no burn or analysis waits, then gated by the music and stored on the main thread.
/// </summary>
public partial class CdLibrary
{
    private readonly record struct LyricResult(int Id, bool Personal, LyricEvent[]? Events, LyricConfig Config, string Scorer, string Hash);

    private readonly Queue<(int Id, bool Personal)> _lyricQueue = new();
    private readonly ConcurrentQueue<LyricResult> _lyricDone = new();
    /// <summary>Failed here: not queued by itself again before a restart.</summary>
    private readonly HashSet<(int Id, bool Personal)> _lyricFailed = new();
    private (int Id, bool Personal)? _lyricRunning;
    private LyricConfig? _lyricConfig;
    private bool _lyricConfigBad;

    /// <summary>The config, the scorer's name and the stamp a timeline made now gets; null when nothing can score here. Main thread.</summary>
    private (LyricConfig Config, string Scorer, string Hash)? LyricSetup()
    {
        bool fake = LyricCheck.On;
        // asked on the main thread: it also resolves LyricModels.Root before any worker reads it
        if (!fake && !(WhisperTranscriber.Available && EmbeddingLyricScorer.Available())) return null;
        if (_lyricConfig == null && !_lyricConfigBad)
        {
            try { _lyricConfig = LyricConfig.Parse(Godot.FileAccess.GetFileAsString(LyricConfig.ResourcePath)); }
            catch (InvalidDataException e) { _lyricConfigBad = true; GD.PushWarning($"[cd] {e.Message}"); }
        }
        if (_lyricConfig is not { } config) return null;
        string scorer = fake ? LyricCheck.ScorerName : EmbeddingLyricScorer.NameOf();
        return (config, scorer, LyricGate.Hash(config, scorer));
    }

    /// <summary>Queues a CD by itself (at start, after its vocal analysis) when its timeline is stale, or <paramref name="force"/>d.</summary>
    private void AutoLyrics(CdInfo cd, bool personal, bool force = false)
    {
        // as the analysis backfill: never a headless client (#1169), never a server's list from a client
        if (!_server && DisplayServer.GetName() == "headless") return;
        if (!personal && !Owns) return;
        // nor a check in a window: it would write into the player's own CDs
        if (!LyricCheck.On && Array.Exists(Core.CmdArgs.All, a => a.StartsWith("--") && a.Split(',')[0].EndsWith("check"))) return;
        // a check's fixture only under the check's hook, and then nothing else
        if (IsFixture(cd) != LyricCheck.On) return;
        if (LyricSetup() is not { } setup || !force && !LyricGate.IsStale(cd.Lyrics, setup.Hash)) return;
        var key = (cd.Id, personal);
        if (force) _lyricFailed.Remove(key);   // another stem: a failure on the old one says nothing
        if (!_lyricFailed.Contains(key) && !_lyricQueue.Contains(key)) _lyricQueue.Enqueue(key);
    }

    private void QueueLyricBackfill()
    {
        if (Owns) foreach (var cd in _all.Values) AutoLyrics(cd, false);
        foreach (var cd in _personal.Values) AutoLyrics(cd, true);
        if (_lyricQueue.Count > 0) GD.Print($"[cd] lyrics: {_lyricQueue.Count} CD(s) to score");
    }

    private string LyricCommand(CdCommand.Op op, int id, List<(CdInfo Cd, bool Personal)> cds)
    {
        if (LyricSetup() is not { } setup) return "Lyric models are missing here (tools/deploy/get-lyric-models.sh): CDs cannot be scored.";
        if (op == CdCommand.Op.LyricsOne && !cds.Any(c => c.Cd.Id == id)) return $"No CD {id} here.";
        int queued = 0;
        foreach (var (cd, personal) in cds)
        {
            bool want = op switch
            {
                CdCommand.Op.LyricsAll => true,
                CdCommand.Op.LyricsOne => cd.Id == id,
                _ => LyricGate.IsStale(cd.Lyrics, setup.Hash),
            };
            var key = (cd.Id, personal);
            if (!want || LyricCheck.On && !IsFixture(cd) || _lyricQueue.Contains(key)) continue;
            _lyricFailed.Remove(key);
            _lyricQueue.Enqueue(key);
            queued++;
        }
        GD.Print($"[cd] /cd queued {queued} CD(s) for lyrics");
        return $"Queued {queued} CD(s) for lyrics ({_lyricQueue.Count} waiting). '/cd analysis' shows progress.";
    }

    private void ProcessLyrics(bool owns)
    {
        while (_lyricDone.TryDequeue(out var r)) Scored(r);
        // burns and the analysis go first: a CD is playable and danced to before it is read
        if (!owns || _lyricRunning != null || _burning || _fixtures.Count > 0 || _reanalysing || _stale.Count > 0) return;
        if (_lyricQueue.TryDequeue(out var next)) Score(next.Id, next.Personal);
    }

    /// <summary>Transcribes (or reads the cached words) and scores one CD on a worker; back through <see cref="_lyricDone"/>.</summary>
    private void Score(int id, bool personal)
    {
        var cd = personal ? _personal.GetValueOrDefault(id) : _all.GetValueOrDefault(id);
        if (cd == null || LyricSetup() is not { } setup) return;
        string ogg = Path.Combine(personal ? PersonalDirectory : Directory, $"{id}.ogg");
        if (!File.Exists(ogg)) return;
        if (CdAnalysis.IsStale(cd)) { GD.Print($"[cd] lyrics CD {id} skipped: its vocal analysis is not current"); return; }
        _lyricRunning = (id, personal);
        var (config, scorerName, hash) = setup;
        string? fake = LyricCheck.On ? Core.CmdArgs.Value("--lyricfake") : null;
        var stop = _backfillStop.Token;
        Task.Run(async () =>
        {
            LyricEvent[]? events = null;
            bool held = false;
            try
            {
                await OneAnalysis.WaitAsync(stop);
                held = true;
                string cache = LyricCache.PathFor(ogg);
                var transcript = LyricCache.Load(cache, WhisperTranscriber.Model, config);
                bool heard = transcript == null;
                transcript ??= fake != null
                    ? await LyricCheck.TranscribeAsync(fake, config, stop)
                    : await WhisperTranscriber.TranscribeAsync(ogg, "auto", config, stop);
                if (transcript != null)
                {
                    GD.Print($"[cd] lyrics CD {id}: {(heard ? "transcribed" : "cached transcript")}, {transcript.Words.Length} word(s)");
                    // saved before scoring: a scorer that fails does not cost the listening again
                    if (heard && config.KeepTranscript) LyricCache.Save(cache, transcript);
                    if (transcript.Words.Length == 0) events = Array.Empty<LyricEvent>();
                    else
                    {
                        using ILyricScorer? scorer = fake != null ? new LyricCheck.Scorer() : EmbeddingLyricScorer.TryCreate(config, ct: stop);
                        if (scorer != null) events = LyricScoring.Run(transcript.Words, scorer, config, stop).Events;
                    }
                    if (events != null && !config.KeepTranscript) File.Delete(cache);
                }
                if (events == null) GD.Print($"[cd] lyrics CD {id} failed");
            }
            catch (OperationCanceledException) { GD.Print($"[cd] lyrics of CD {id} stopped: the library left"); }
            // the type only: a message could quote the words
            catch (Exception e) { GD.Print($"[cd] lyrics CD {id} failed: {e.GetType().Name}"); }
            finally { if (held) OneAnalysis.Release(); }
            _lyricDone.Enqueue(new LyricResult(id, personal, events, config, scorerName, hash));
        });
    }

    /// <summary>Main thread: gates the events by the music and stores them; a CD gone meanwhile stays gone.</summary>
    private void Scored(LyricResult r)
    {
        _lyricRunning = null;
        string dir = r.Personal ? PersonalDirectory : Directory;
        if (r.Events is not { } events)
        {
            _lyricFailed.Add((r.Id, r.Personal));
            return;
        }
        CdInfo With(CdInfo cd)
        {
            var kept = LyricGate.Apply(events, LyricMoodRuntime.MusicEnergy(cd), r.Config.ExcitedMinEnergy, r.Config.CalmMaxEnergy);
            GD.Print($"[cd] lyrics CD {r.Id} scored: {kept.Length} event(s), {events.Length - kept.Length} dropped by the music gate");
            return cd with { Lyrics = new LyricTimeline { ConfigHash = r.Hash, Scorer = r.Scorer, Events = kept, Version = LyricGate.Current } };
        }
        // joined a server meanwhile (#2126): this computer's own list only
        if (!r.Personal && !Owns)
        {
            bool there = false;
            KeepOwn(r.Id, mine =>
            {
                there = mine != null;
                return mine == null ? null : With(mine);
            });
            if (!there) DeleteTranscript(dir, r.Id);
            return;
        }
        var list = r.Personal ? _personal : _all;
        if (!list.TryGetValue(r.Id, out var listed)) { DeleteTranscript(dir, r.Id); return; }
        Store(With(listed), r.Personal);
    }

    /// <summary>A timeline kept for playing but due again, also after a restart: its stamp cleared.</summary>
    private static LyricTimeline? Outdated(LyricTimeline? lyrics) =>
        lyrics == null ? null : new LyricTimeline { Scorer = lyrics.Scorer, Events = lyrics.Events, Version = lyrics.Version };

    private static void DeleteTranscript(string directory, int id)
    {
        try { File.Delete(Path.Combine(directory, $"{id}.lyr.json")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[cd] could not delete the transcript of CD {id}"); }
    }
}
