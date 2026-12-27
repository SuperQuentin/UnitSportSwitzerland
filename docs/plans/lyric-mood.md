# Lyric mood: emotion from the words sung, emoji over the crowd and on the screens (#2552)

Stacked on #2501 / PR #2512 (`SongMood`: the mood from the music alone). This adds the words.

## Decisions (Dec 18 2026)

- **Display**: both, crowd first (emoji rising from the audience), then a layer on the LED screens.
- **Base**: branch `feat/2552-lyric-mood` from `feat/2501-concert-sing-along`; rebase on `main` once #2512 merges.
- **Axes**: four, each with two poles; a new `Calm` face appended to `FaceExpression` (append only).

  | Axis | + pole: face, head fx | - pole: face, head fx |
  |---|---|---|
  | `joy_sadness` | Joy / Laughing, Sparkles | Sad / Crying |
  | `love_anger` | InLove, Hearts | Furious, Steam |
  | `excitement_calm` | Starstruck, Sparkles | **Calm** (new), none |
  | `surprise_boredom` | Shocked, Exclaim | Deadpan / Sleepy, Zzz |

- **Who transcribes**: the server, small Whisper model, on the analysis backfill with the separation's thread budget;
  a larger model only where a machine opts in. Clients analyse only their personal CDs; phones, headless and online
  clients never analyse the server's CDs (same rules as `audio/cd-vocal`).
- **Languages**: FR, DE, IT, EN; Swiss German is transcribed as German (Whisper has no Swiss German), quality noted.

## Pipeline (`src/Audio/Cd/`, on `CdLibrary`'s backfill, after the vocal separation)

1. **Input**: the vocal stem `<id>.voc.ogg` (the mix when there is none), ffmpeg to 16 kHz mono.
2. **Transcribe** with word timestamps (route chosen in phase A). Drop words where the `voc` lane's level is under the
   gate: Whisper invents text over instrumentals.
3. **Transcript cache**: `<id>.lyr.json` beside the CD (`CdBurner.StemPath` style), deleted with it, own version
   (`LyricTranscript.Version`) and the ASR model's name. Never sent, never logged, never in the repo.
4. **Score**: windows of ~6 words / ~3 s, step 1 word, on the original text. Pole = mean of the anchors' embeddings;
   `axis = normalize(pos - neg)`, `mid = (pos + neg) / 2`; score = `dot(v - mid, axis) / (|pos - neg| / 2)`, clamped
   to [-1, 1]. Scorer interface `ILyricScorer`: embedding projection first, an emotion classifier second.
5. **Smooth**: centred window (offline, so no lag), hysteresis (on above `t`, off below `0.7 t`), minimum duration,
   cooldown per axis.
6. **Events**: `LyricEvent(t0, t1, axis, pole, intensity byte)`, a few hundred bytes per song, in `<id>.lyrics.json`
   with the scoring config hash, carried on `CdInfo` and sent with `Added` like the analysis. Rescoring (new anchors,
   thresholds) reuses the cache. `CdAnalysis.CurrentVersion` is **not** bumped: no re-separation of the library.

Config (axes, anchors, thresholds, windows, model names) is a JSON data file read with the invariant culture.

## Runtime

- `LyricMoodRuntime.At(cd, songT)`: the active events, allocation free, like `CdAnalysisRuntime`.
- At a concert everything reads `ConcertRig.HeardSongTime`; elsewhere a radio's song time on `ClockSync.ServerNow`.
  Nothing per frame on the wire; a late joiner sees the same.
- **Crowd emoji**: a pool of quads (one mesh, one shader, `instance uniform` per slot) spawned over crowd members near
  the event's intensity, rising and fading in the shader. No mesh rebuild, no per-frame allocation.
- **Screens** (phase E): an emoji layer composited over the screen clip.
- **Faces and moves**: `SongMoodReader` blends the lyric pole into valence/energy (words lead on a sung part, music
  leads on the rest; the rule is tuned in phase F).
- Desk: lyric emoji on/off and intensity, replicated with the other cues. `/concert debug`: a bar per axis.
- `/cd lyrics [stale|all|<id>]` (admin online), `--lyrictable <file>` tuning probe to `test_output/lyrics/`.

## Phases

- **A. Spike** (no game code): pick the ASR route (whisper.cpp executable vs Whisper on OnnxRuntime) on word timing
  on a sung clip, speed, RAM, Windows and Linux; prove the embedder's tokenizer gives the reference token ids in C#;
  model licences and sizes. Result in a note.
- **B. Transcript and scorer**: cache, scorer, smoothing, the tuning probe; unit tests on fixed vectors, model tests
  skipped without the models. Anchor tuning by hand on real CDs.
- **C. Events on the wire**: `CdInfo`, `Added`, the backfill queue, `/cd lyrics`; net check with a late joiner.
- **D. Crowd emoji and debug bars**, Cartoon then PS1/Realistic; desk toggle.
- **E. Screens layer.**
- **F. Faces and moves**: the `Calm` face (model viewer, `--avatars ... expressions`), the blend into `SongMoodReader`.
- **G. Classifier scorer** and the comparison in the probe.

## Not in scope

Live microphone (#659), karaoke text on screen (the lyrics are never shown), an export to Resolume/TouchDesigner.
