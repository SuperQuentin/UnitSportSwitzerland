# Audio (`src/Audio/`)

All audio is synthesised at startup; the only audio files are the CDs players burn (`Cd/`), plus live web radio relayed by the server (`Live/`).

Index only: one line per note in `docs/notes/audio/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/audio`.

## Architecture

- `audio` — Audio: (`src/Audio/`, all synthesised, no audio files; every player routes to the `Sfx` bus that `SfxBus.Ensure()`...
- `ears` — The listener is `Audio/Ears` at the body's head (`FootPlayer.EarFrame`), never the camera (#375); ask `Ears.Of/FrameOf` for the ear; `Ears.Cabin`/`Shut` for a closed vehicle
- `mixing` — Bus tree (Master limiter; Sfx world + cabin filter; Player own body; Music), level targets, reverb values per space, footstep structure, sources (#375)
- `cd-beat` — CDs (`Audio/Cd/`): burnt on the server from a YouTube link (yt-dlp + ffmpeg, worker thread), C# beat/style analyser, `--beatcheck`, streamed as `AssetKind.Cd`; personal CDs (negative ids, burnt on the client, `user://cds/personal`); a client's own burns stay out of the server's list (#2126)
- `cd-vocal` — The singer (#1153): MDX-Net vocal model (fetched, never shipped) or centre fallback at burn, `VocalAnalyzer` (pitch, syllables, vowel, aperture, consonants, runs), `CdAnalysis` v4, voice/music stems and the owner's mix (`AudioStreamSynchronized`), `/cd analysis|reanalyse`, `--vocalstem`
- `song-mood` — #2501: `SongMoodReader.At(cd, t)` -> `SongMood(valence, energy, SongFeel)` from the analysis a CD already has (sung pitches' major/minor by key profiles, brightness, level, tempo, section, melody, drops), leant by the words of a lyric timeline (`MusicAt` = music alone); per-section table built once, eased over 2 s; drives dancers' and artists' faces (`DanceFace.Mood`), move weights (`DancePick`) and artists' energy; `--beatcheck` mood line, `SongMoodTests`
- `lyric-mood` — #2552: emotion from the words sung (Whisper small via the whisper.cpp exe, MiniLM ONNX embedder, `Microsoft.ML.Tokenizers`), spike numbers, pinned model URLs and hashes; phase B `Lyrics/`: transcript cache, scorer, events, `--lyrictable`, `tools/deploy/get-lyric-models.sh`; phase C: `CdInfo.Lyrics` queue and wire, music gate, `LyricMoodRuntime`, `/cd lyrics`, the version people see (`LyricGate.Current`, #3126), `tools/lyricnetcheck.sh`; phase F: words in `SongMood` (`WithWords`, 2 s feel slots, `SongFeel.Calm`); phase G: emotion classifier as a second scorer, compared, not switched (`--lyricmodel compare`, `GemmaTokenizer`, `--emotions`)
- `hearing` — Music bus + Settings slider (#261), `Hearing`: speakers muffled behind walls (ray), heard across interiors through linked doorways by the leaf's swing, or through the walls
- `web-radio` — Car radio (`Audio/Live/`, #179): 14 live stations, U / P, `FootPlayer.CarRadio` + `VehicleState.Radio` (a CD instead: `CarCd`, #211), the server taps each stream with ffmpeg and relays µ-law on the shared clock so every client plays the same sample; `tools/webradiocheck.sh`
- `venue-music` — #1244: `VenueMusicSource` points on the radio relay, one in each venue room and a quiet one behind each venue door; stations by venue kind and language (`VenueStations`: Swiss regions, English Radio Paradise mixes in Ontario, #2433); when the relay is silent, our own XM/MOD player (`Audio/Tracker/`) plays 26 public-domain/CC0 modules from `assets/music/venues/` on the shared clock; `--trackercheck`; the venues' synthesised ambience (`VenueAmbience`: murmur, cutlery, popcorn, pool, darts...) as loud as a room is full; `--soundswav`
- `perf-surface-grid` — `Surfaces.At(..., this)` for a vehicle; road lookups go through the 32 m `RoadIndex`, never a full tile scan; `--surfacecheck` (#221)
- `sound-player` — `--sounds`: every synthesised sound by category with its waveform, found by reflection (static banks/streams) plus `[SoundShowcase]` sets; `--sounds,check` flags clipped/NaN/silent and loops ending past their last frame
- `perf-engine-synth-idle` — `EngineSynth` stops its player once silent for 0.2 s and plays again when the level rises; push samples through the reused `_push` span, never a new array per frame
- `site-sounds` — Building sites at work (#617): `SiteSfx` synthesis (hammer, grinder, vibrator, public `Beeper`, radio, crane motor), `SiteSoundPlan` (pure: kind and place by phase, silent outside `CraneMotion.Working`), `SiteSounds` (client node, 2 nearest sites within 150 m)
- `arrival-music` — #3295: `Audio/Arrival/`: a synthesised piece and a title where the view opens after a real effort (pass, summit, crest); three pieces by hour and height; `--arrivalmusiccheck`, `ArrivalTriggerTests`
