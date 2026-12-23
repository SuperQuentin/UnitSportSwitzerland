# Lyric mood: emotion from the words sung (#2552)

Plan: `docs/plans/lyric-mood.md` (on `main`). This note holds what was measured and decided as it is built.

## Phase A spike (Dec 18 2026, Windows, 12 threads, CPU only, machine not idle: times +-20 %)

Three 60 s clips of separated vocal stems (FR sung, EN, FR rap). The local library has no DE or IT song:
those languages are untested.

- **ASR: the whisper.cpp executable, run like ffmpeg/yt-dlp** (argument list, from `bin/` or PATH), model
  `ggml-small.bin` (fp16). Not Whisper on OnnxRuntime: exports exist (onnx-community/whisper-small, ~970 MB fp32)
  but we would write the mel front end, the KV-cache decode loop, the timestamp token rules and the DTW ourselves.

  | Model | RAM | 60 s at 4 threads | 60 s at 10 threads |
  |---|---|---|---|
  | small | 0.84 GB | 13-18 s | 10-13 s |
  | small q5_1 | 0.55 GB | 21-23 s | 15.5 s |
  | medium | 2.15 GB | 45-60 s | 38-45 s |
  | medium q5_0 | 1.2 GB | 53-72 s | 35-61 s |

  Small at 10 threads is ~0.2x real time (a 4 min song ~50 s, under the separation's ~110 s). Quantised models are
  slower here and only save RAM. Medium gives no better timing. The language was detected right on all clips.
- **Word timing**: `--max-len 1 --split-on-word -ojf`, the native word offsets. Against the stem's vocal onsets:
  median error 40-60 ms on rap, 145-190 ms on sung lines (p90 ~400 ms). Plan for +-150 ms; ample for 3 s windows.
  `--dtw` does nothing without `-nfa` (`t_dtw` stays -1, silently), and with `-nfa` it is 200-350 ms late: unused.
- **Hallucination**: on an instrumental stem with leaked music, small wrote nothing and medium wrote 33 words in
  language "nn" that the level gate cannot catch (the leak keeps the level up). So: small, and drop segments whose
  language is not the song's. A gate at 5 % of the loud vocal dropped half the words of a soft song, real ones:
  use ~1-2 %.
- **Embedder: `paraphrase-multilingual-MiniLM-L12-v2`, fp32 ONNX** (470 MB, 4.2 ms a window at 4 threads, 0.93 GB
  RAM; cosine 1.000000 to sentence-transformers with mean pooling on OnnxRuntime 1.30.0). Few threads: 10 threads
  were slower on short windows. The quint8 file (118 MB) drifts (cosine 0.996): not used. mpnet-base separates the
  poles better (below) but is 1.1 GB, 1.9 GB RAM and 3x slower: kept as the opt-in larger model.
- **Tokenizer: no workaround.** `Microsoft.ML.Tokenizers` 3.0.0 `SentencePieceTokenizer.CreateFromTokenizerJson`
  gives the Hugging Face ids on 10/10 sentences (FR/DE/IT/EN, accents, negation). The `.bpe.model` route also works
  with `id + 1` and `<s>` 0, `</s>` 2. MiniLM and mpnet share one `tokenizer.json`.
- **The scoring idea** (5 French anchors a pole, the plan's projection): "je suis heureux" +1.00, "je suis triste"
  -0.65, "je ne suis pas content" -0.26 (MiniLM); mpnet -1.00 / -0.75, "I am not happy" -0.71, "non sono felice"
  -0.74. Negation leans the right way. **Neutral text is not neutral**: "la table est en bois" +0.43, so the axis
  midpoint must be calibrated on neutral sentences (or the score's mean over a song taken off) in phase B.
- **Licences**: whisper.cpp MIT; Whisper weights MIT (openai/whisper); both embedders Apache-2.0. Classifier
  candidate for the second scorer: `MilaNLProc/xlm-emo-t` (XLM-R base, anger/fear/joy/sadness, PyTorch only, no
  licence on its card, its GitHub repo MIT): confirm before use; it has no love/surprise/calm labels.

## Pinned downloads (for `tools/deploy/get-lyric-models.sh`, never shipped, into `user://models/`)

whisper.cpp release `b5907` (a CI pre-release of 20 Nov 2026; v1.9.6 has no assets):
- `https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip`
  `ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b`
- `.../b5907/whisper-bin-ubuntu-x64.tar.gz` `a6199027fe5b4239c84171d2bca4c0ff44ec86a515494d5a39b237b212d429bd`
  (**not run yet**: the Linux build is untested)

`https://huggingface.co/ggerganov/whisper.cpp/resolve/main/`:
- `ggml-small.bin` `1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b`
- `ggml-medium.bin` `6c14d5adee5f86394037b4e4e8b59f1673b6cee10e3cf0b11bbdbee79c156208`

`https://huggingface.co/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2/resolve/main/`:
- `onnx/model.onnx` `10f7a088420252b26caf819236ca2c9d2987afd0fc06fec7553b542a5655a05a`
- `tokenizer.json` `2c3387be76557bd40970cec13153b3bbf80407865484b209e655e5e4729076b8`

`https://huggingface.co/sentence-transformers/paraphrase-multilingual-mpnet-base-v2/resolve/main/` (opt-in):
- `onnx/model.onnx` `253e00bb467fcdcac714a7b2443330c28ffbecb6d1f791c92caaf2af468bfbaa` (same `tokenizer.json`)

## Open for phase B

- Midpoint calibration (above); the vocal gate at 1-2 %; dropping wrong-language segments.
- A DE and an IT song to test with (none in the local library).
- Run the Linux whisper.cpp build on the server's CPU before trusting the server budget.

## Phase B: transcript, scorer, events (`src/Audio/Cd/Lyrics/`)

No display yet; phase C (below) runs it by itself. Models: `tools/deploy/get-lyric-models.sh [--mpnet]` into
`user://models/lyrics/`. Probe: `--lyrictable <CD ogg> [--lyriclang fr] [--lyricmodel mpnet]` (CSV and transcript
cache in `test_output/lyrics/`), `--lyrictable text:"..."`, `--lyrictable check`. Anchors and thresholds:
`assets/lyrics/lyric_mood.json`.

- **Whisper flags: `-mc 0`.** Without it one bad 30 s window silences the rest: the same rap stem, one 16-bit step
  apart, gave 367 words or 38 (223 with `-mc 0`). Feed it the decoder's own samples.
- **Neutral is zero at the neutral anchors' projection** (`AxisProjection`), not the poles' midpoint. The neutral
  anchors are half prose, half lyric-register lines.
- **+1/-1 is mean + 1 standard deviation of that pole's anchors**, not its centroid (which every short sentence reached).
- **Threshold**: per axis and side, config `on` raised to the 95th percentile of the neutral anchors' scores
  (`LyricScoring.Thresholds`); `off` = `offRatio` x that. Today it engages once (`excitement_calm` +0.53).
- **Cache miss** also when the vocal gate or the allowed languages differ from the transcript's.
- The scoring maths has a version in the scorer's name (`EmbeddingLyricScorer.Algorithm`), so in the config hash: bump it
  when the maths changes.
- **Language** is one a file (whisper-cli): outside fr/de/it/en the transcript is empty.
- **Loop rule**: 4+ back-to-back repeats at equal intervals are dropped only where under half the stretch is above
  the gate.

Measured (Dec 22 2026, loaded machine, 3 whisper threads): ASR 48-247 s a song, scoring 1-8 s, peak 1.3 GB.

`--lyrictable check` (two held-out sets, never anchors; do not edit them to pass):

| | pairs | neutral lines |
|---|---|---|
| set 1 (prose neutrals), before -> after calibration | 16/16 -> 16/16 | 6/8 -> 8/8 |
| set 2 (lyric register), before -> after | 7/8 -> 7/8 | 1/12 -> 6/12 |

Still failing: "bored" yawning German line leans surprised (+0.27); neutral lyric lines read excited (up to +0.68)
or bored (down to -0.74). Over 8 sung CDs, per-song median of the smoothed score: joy 0.00, love -0.06,
excitement +0.27 (positive on 8/8, events +17 -0), surprise +0.08. So `excitement_calm` is still one-sided; a
song's own mean is deliberately not subtracted. mpnet (not fetched here) is worth comparing on set 2.

## Phase C: stored, sent and run by itself (`CdLibrary.Lyrics.cs`)

- **Stored** in `CdInfo.Lyrics` (`lyrics` in `<id>.json` and `library.json`, absent when null). **Wire**: `t0`, `t1`
  (float[]), `kind` (byte, axis x 2 + positive), `level`; no hash, scorer or text; a malformed one reads null. No
  protocol bump: an older peer ignores the key. Read it with `LyricMoodRuntime.Sample(cd, songT, axes)` (-1..1 per axis,
  0.4 s ease inside each event, no allocation).
- **Queue**: the library's owner only, never a headless client, never a server's list on a client, never a phone. After
  every burn and analysis, one at a time under `OneAnalysis`, only with current vocal analysis. Queued at start and after
  a vocal analysis (which also deletes `<id>.lyr.json` and clears the stored stamp). Stale = no timeline, or another
  `LyricGate.Hash` (config, scorer name, `LyricGate.Version`). A failure is not retried by itself before a restart.
  Fixture CDs are skipped.
- **Music gate** (`LyricGate`): `excitement_calm` only; excited needs mean `SongMoodReader` energy >= 0.55, calm
  <= 0.45 (`music` in the config); no analysis drops both. `--lyrictable` on a CD with its `<id>.json` beside it shows
  what it drops.
- `keepTranscript: false` deletes the words once scored (a rescore listens again).
- `/cd lyrics [stale | all | <id>]` (admin), counts in `/cd analysis`. A player's machine runs whisper-cli below normal.
- **Check**: `tools/lyricnetcheck.sh`, a fake transcript and scorer (`--lyricfake <go file>`: no export, fixture CDs only).
- **Linux**: `tools/deploy/remote-setup.sh` runs `get-lyric-models.sh` (about 1 GB, once; a failed download only warns).
  The pinned build ran on Ubuntu 22.04 in WSL (a 30 s vocal clip transcribed; it starts without `LD_LIBRARY_PATH`, which
  `WhisperTranscriber` sets anyway). The setup step and a real server have not been run.

## Phase D: emoji over the crowd (`src/Concert/ConcertEmoji.cs`, `EmojiRules.cs`)

- One MultiMesh of 96 quads under `ConcertCrowd`, `shaders/concert/crowd_emoji.gdshader`: an instance is written once
  (head, glyph row, birth, seed, size); billboard, rise and dithered fade run in the shader off `now`.
- Glyphs are `HeadFxNode`'s atlas (`HeadGlyph`, + pole first): joy/sad face, heart/angry face, star/calm face, "!"/Z.
- Driven from `ConcertRig.DriveCrowd` with the time the listener hears (or `CrowdSong`); a song change or a jump of
  0.5 s starts afresh. 14 a second per axis at full strength, so about 35 in the air per axis.
- Heads: in view, mostly within 60 m of the camera, never within 3 m, 15 % anywhere; picked per client, not replicated.
- Size grows with distance (0.5 to 3.5 m), about the same on screen from floor to bowl.
- Desk level: `CueKind.Emoji`, `/concert cue emoji <0..1>`, the Lights page's "Lyric emoji" (named "Crowd emoji" until phase E); in `State`'s `Vector3` mix
  (protocol 112). Like Master and the PA mix, the fader does not move to show another peer's level.
- `/concert debug`: a bar a lyric axis (-1..1), "no lyrics" without a timeline.
- **Check**: `--concertemojicheck` (made-up timeline through `CrowdSong`; headless on the fixture for the logic,
  windowed on the real tiles with `--style` for pictures `test_output/concert/emoji_*` and frame times);
  `tools/concertnetcheck.sh` (the level on the other client and on a late joiner).

## Phase E: emoji on the stage's screens (`src/Concert/ConcertScreenEmoji.cs`)

- One MultiMesh a screen, `shaders/concert/screen_emoji.gdshader`: quads flat on the wall (front only), 30-40 % of its
  height, rising from the bottom edge to the top in 5 s; fragments outside the wall are discarded. Drawn 3 cm proud and
  pulled towards the eye by a share of the distance (more per instance), so nothing z-fights far off.
- Over pixels, camera feed and imported video alike; dimmer and strobe wash as the video quad, hidden at <= 5 %.
- **Deterministic**: at most one born per fixed slot of song time; song id, screen index and slot hashed
  (`EmojiRules.OnScreen`) into the birth's jitter, threshold, axis, x (golden-ratio steps between slots), size and sway; lyric axes sampled at the birth.
  Born when (sum of the axes, capped at 1) x the desk level passes the threshold. The slots that could be in the air are
  written as they come due, so a seek, a late arrival or coming back shows the same wall. Nothing on the wire.
- At full strength 6 at once on an 11 x 6.5 m side screen, 8 on a centre wall (`ScreenMax`).
- On the camera clip new ones keep to the outer thirds. One already rising when the clip changes stays where it is, and
  a client that arrives within 5 s of the change may place that one differently.
- Same desk level as the crowd (`/concert cue emoji`, "Lyric emoji").
- `--concertemojicheck` covers both (pictures `screen_emoji_*`); it sets the screens' DMX from outside.
- No check queues lyric jobs on its own (an arg ending in `check`, without the lyric check's hook): in a window it wrote into the player's own CDs.

## Phase F: the words in the song's mood, the Calm face

- `SongMoodReader.MusicAt` is the music alone; `At` and `SectionFeel` add the words (`SongMoodMath.WithWords`).
  **The music gate and `--cdtable`'s valence and energy read `MusicAt`**: with the words in, a stored timeline would
  change its own gate. `LyricGate.Version` is unchanged.
- Valence: pulled up to 0.7 of the way to the words' side (joy + love, sadness and anger against). Energy: at most
  0.15 (excited +0.08, calm -0.12, anger +0.1, sadness -0.1), since the scores lean excited on every song.
  Surprise/bored changes nothing. All three axes 0: the music, bit for bit.
- Feel: an axis at 0.45 or more names it (`ClearWords`: calm -> `Calm`, love below energy 0.65 -> Tender, anger ->
  Intense, sadness below 0.65 -> Melancholic), else `FeelOf` of the blended numbers.
- **A CD with lyrics picks `At`'s feel once a 2 s slot of song time** (`FeelSlot`: the section's steady mood, the
  strongest event through half the slot), a pure function of song time. Recomputed every frame from the eased axes and
  the live loudness it flickered. `SectionFeel` takes the words' mean over the section, cached on the timeline
  (`LyricTimeline.Feels`, tied to the analysis; a field, so neither saved nor sent).
- Measured (`--cdtable`, 10 of the sung CDs, events rescored from the cached transcripts), feel switches a minute,
  shortest feel held: music alone 1.1-3.9 (6.3 s); per frame 2.5-34.9 (0.05 s); per slot 1.4-5.4 (2.0 s). No CD's words
  said calm.
