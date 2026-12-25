# CDs: burnt on the server from a YouTube link, beat-analysed in C# (`src/Audio/Cd/`)

- **One library per server**, `CdLibrary` at `World/CdLibrary` on both sides (RPC path). Files under
  `user://cds/<id>.ogg` + `<id>.json` + `library.json`. A CD is a track in this list, **not** an
  inventory item (stacks carry no per-instance data). Clients get the list on connect (`Library`)
  and additions (`Added`); a client's `RequestBurn(url)` goes to the server, offline it burns locally.
- **Personal CDs (#168).** "Just for me" in the radio panel burns on the player's own machine
  (`RequestBurn(url, personal: true)`, same `CdBurner`, so the client needs yt-dlp/ffmpeg too) into
  `user://cds/personal/` with its own `library.json`. Ids are **negative and random** so they never
  collide with the server's (positive) or another player's. `CdLibrary.Find` looks in both lists;
  `CdCache.LocalPath` answers a negative id from the personal list only (in memory, so a second
  client sharing the same `user://` does not pick it up), and never fetches one. Others see
  "someone's own CD" and hear nothing; the server takes the owner's length, capped at 10 min.
- **A client's own burns never enter the server's list (#2126).** A client's library owns its
  folder until it is online (`Owns`): at start it loads it and may burn (defaults, the chess type
  beat) or re-analyse. A result that lands after the join goes to `KeepOwn` (its own index and
  `.json`), never to `_all`, which is the server's: the same id is another song there. Before, the
  panel showed the local title over the server's audio, and `Save()` overwrote the own `library.json`
  with the server's list. `tools/radiosongcheck.sh` joins with a burn in flight.
- **Burning runs where the library is** (dedicated server, or the offline client), never on a client
  for someone else. `CdBurner`: `yt-dlp` (best audio stream as is, `--print title`/`after_move:filepath`, `--encoding utf-8` read as UTF-8: else Windows prints the console code page and "Véronique" lands as U+FFFD)
  → `ffmpeg` to mono 22.05 kHz s16le on stdout for the analyser → `ffmpeg` to stereo Vorbis q2
  (~80 kbit/s, ≤ 10 min, ~6 MB). Tools from `bin/` next to the exe (shipped in releases), else PATH, like the GPX export's ffmpeg; missing → a status
  line, nothing else. Argument lists, never a shell string: the link is user input. Hosts are
  whitelisted (youtube.com, youtu.be, music.youtube.com); one burn at a time, one per player per
  minute; a local file path is accepted only from this process (`--cdfixture <wav>` for tests).
- **The bundled beat is burnt once per PC (#2827).** From the editor build a start without the chess type beat, so every
  test run (empty `user://`), takes the finished CD, analysis and stems from `<temp>/unitsport-cd/beat-<song>-v<version>-<vocal
  model>` (`CdLibrary.Bundled.cs`). Not there: burnt and analysed as any CD, then kept. `CdAnalysis.CurrentVersion` is in
  the name, so raise it when the analyser changes; delete the folder to burn again. 72 of 122 launches of a day burnt it.
- **Default CDs (#718).** `CdLibrary.DefaultUrls` (the chess type beat first, then 9 songs): an
  exported build (`OS.HasFeature("template")`, or `--defaultcds` from the editor) burns each link it
  has no CD of yet (`CdInfo.Source = "default:<url>"`) through the fixture queue at start, one at a
  time; a failed one is tried again next start. No audio ships: the songs are not openly licensed.
  Dev runs and checks skip it, offline, so a `--cdfixture` never waits behind a download.
- **Check fixtures stay out of the release.** The checks (`--cdfixture`, `--radiopersonal`) burn test
  sounds into the same `user://cds` a release on that machine reads. A fixture CD is marked
  `Source = "fixture:<name>"` (older ones are known by name: radiofixture, radiofixture2,
  radiopersonal, carcdA, carcdB), and an exported build that is not itself a check drops them and
  deletes their files at load (`CdLibrary.DropFixtures`). Dev runs keep them, so checks reuse them.
- **From a player's own file (#736).** The burn box's "From a file…" opens the system picker
  (`CdUploadRules.Extensions`: mp3 ogg wav flac m4a opus aac, up to 20 MB). "Just for me", offline
  or on the host it is burnt here (ffmpeg only, no yt-dlp). Online, shared: `CdUpload` (at
  `World/CdUpload`) asks the server with the name, size and SHA-256, then streams 32 KB chunks, 16
  ahead of the server's acks (a 20 MB song does not choke the game's link). The server refuses
  before a byte is kept unless: the player may burn, one upload a minute each and two at once, the
  size and extension, a **working antivirus** (`CdScanner`: ClamAV `clamdscan` then `clamscan` on
  Linux/macOS, Windows Defender `MpCmdRun.exe` from ProgramData's newest platform folder; checked on
  a harmless file at boot, `AvailableAsync`) and **free disk space** (500 MB left after 3x the file).
  No antivirus means uploads are off ("this server cannot check files for viruses"), YouTube links
  still work. Chunks go in order from that peer only into `user://cds/uploads/<peer>_<guid>/`
  (`CdUploadRules.SafeName`: no folders, plain characters, an audio extension), then the size and
  hash must match, the scan must say clean (`CdScanner.Interpret`: ClamAV exit 0/1, Defender by its
  text, since MpCmdRun also exits 2 when the scan itself fails), and only then `CdLibrary.BurnUpload`
  runs the normal burn: ffmpeg decodes it (no audio, no CD), cuts it at 10 min, re-encodes it, and
  only that Ogg is kept; the upload folder is deleted whatever happens. A stalled upload (30 s), a
  peer leaving, or a crash (the folder is wiped at server start) leaves nothing behind. **A Linux
  server needs ClamAV** (`apt install clamav clamav-daemon`, `freshclam`) for uploads.
  Check: `tools/uploadcheck.sh` (net tier): a client uploads a generated song, the server scans it
  (Defender here), it lands in the shared list; a second upload straight after is refused.
  Tests: `CdUploadTests` (extensions, names that try to climb out of the folder, scanner verdicts).
- **Threading.** The burn is a `Task.Run`; progress and the result cross back through
  `ConcurrentQueue`s drained in `_Process`, because an RPC sent off the main thread never arrives.
- **`BeatAnalyzer.Analyse(mono, rate)`** (pure C#, ~0.5 s for 4 min): Hann 1024 / hop 256 spectral
  flux onset envelope → autocorrelation over 60–200 BPM with a log-Gaussian prior at 120 and a
  half/double check preferring 90–150 → parabolic refinement → comb phase search snapped to onsets
  for `BeatOffset` → rule table (bpm, onsets/s, <150 Hz share, centroid, RMS variance) for
  `MusicStyle` (Pop/Rock/Electronic/HipHop/Chill/Folk). Style thresholds were tuned on synthetic
  signals only. `--beatcheck` runs `SelfCheck()` on synthetic clicks (bpm ±2, offset ±30 ms; downbeat
  from an accented kick, kick envelope on the clicks ±1 frame, quiet/loud halves -> one boundary
  ±1 bar, Calm then Peak, JSON and dict round trip).
- **What a CD carries** (`CdInfo`): id, title, duration, bpm, beat offset, style, energy, and
  `Analysis` (#725, JSON `"analysis"`, null on older CDs). Radios and dancers derive everything else
  from `StartedAt` on the shared clock (`docs/notes/net/clock-sync.md`): nothing per frame on the wire.
- **`CdAnalysis`** (`BeatAnalyzer.AnalyseFull`, same STFT pass, ~1.3 s for 4 min): `av` version
  (`CdAnalysis.CurrentVersion`), `env` base64 of 20 Hz frames x 2 bytes (RMS loudness, <150 Hz onset
  "kick", each 0..255 per track), `downbeat` 0..3 (beat phase with the most low onset + band change),
  `sections`/`kinds` (bar features -> z-scored cosine self-similarity -> Foote novelty over 8 bars,
  peaks >= 4 bars apart, snapped to bars; `SectionKind` Calm/Groove/Peak by loudness vs the track's
  bars, Chorus = loud sections alike). RPC dict: `env` as string, `ss`/`sk` packed arrays, keys
  optional. The chess type beat is analysed on its hand-set grid (`CdBurner.Grid`).
- **v2 (#885, for the concert desk)**: `bands` base64 of 20 Hz frames x 4 bytes (snare-band onset
  1.5..5 kHz, hi-hat onset >6 kHz, bass level <150 Hz, each per track; brightness = centroid on a
  log scale 200 Hz..5 kHz), `drops` (a bar whose bass is back >= 1.8x the two before, louder, held,
  >= the median bass; 8 bars apart) and `builds` (where the bass went out before each, 2..16 bars).
  `SampleBands(cd, t, ...)`, `DropAt(cd, t, out sinceDrop, out build)`. `--beatcheck` case 8: a
  synthetic build and drop, snares told from kicks, hats in the build.
- **Hard electronic (#2130, `HardDance`, `CdInfo.Hard`)**: told from a v2+ block at load, no re-analysis
  (`CurrentVersion` unchanged), kept per block (`CdAnalysis.HardCache`, never stored or sent: -1 not yet,
  else a mask, bit 0 the intro, bit i + 1 drop i). **Per section**, for rap and hardstyle hybrids: the intro
  (to the first build) and each drop (to the next build or the end) judged alone; the song is hard when one
  drop is (a hard intro alone is not). Tempo 143..180, or half of it (71.5..90, the grid took every other
  kick; "i kissed a girl (hardstyle)" is a 170 on an 85 grid, #2501): **then the kicks are walked at the doubled tempo** (`HardDance.Tempo`; on the 80 grid the "between
  two beats" frame was the next kick and the crest fell to ~1). Per section, where the bass is in (within two
  beats, so a half-time kick's gaps count) and outside the builds, >= 16 beats: a strong low onset on >= 80 %
  of beats and weak between them (crest >= 1.5); the kick's distortion in the snare band on odd and even
  beats of the real tempo alike (weaker/stronger >= 0.45, >= 0.2 of the track's), which a clean kick under a
  clap on two and four fails. `HardDance.At(cd, t)`: the hard moves play in a hard drop's section and the
  break and build into it, in the intro when it is hard; elsewhere in a hard song the crowd dances as for any
  song. `HardDance.Crouch(cd, t)` ramps 0..1 over the last 8 bars (real tempo) into a drop (the analysis'
  build reaches back over the whole bass-less break). `--beatcheck` case 9 on `HardDance.Synth` tracks:
  hardstyle hard; house 126, a clean kick at 150 and a drop-less hardstyle loop not; a hybrid (`Hybrid`:
  half-time intro, a hardstyle drop, a half-time drop, at 160 on an 80 grid) hard in its hardstyle drop only.
  Real hybrid, VALD "PROZACZOPIXAN RELOADED" (79.99, drops 20/44/71/107 s): fourfloor/crest 0.84/6.3,
  0.87/10.2 (hard), 0.22/1.5, 0.38/1.8 (not). Edge, accepted: halved DnB, happy hardcore and hard techno
  at 150 can pass, all "hard" for now. Thresholds tuned on synthetic tracks and that one CD.
- **Backfill**: at start the library queues its CDs (shared where it owns them, and personal) whose
  block is missing or older than `CurrentVersion`, one at a time on a worker: ffmpeg decodes the Ogg
  (`CdBurner.ReanalyseAsync`, stored grid), `.json` + `library.json` rewritten, the server re-sends
  it with `Added` (a listed id is replaced). No ffmpeg: stops quietly. Separate from the burn queue,
  so a `--cdfixture` never waits. Bump `CurrentVersion` when the analyser changes.
  - **Bounded** (#1169): one separation in the process at a time (`OneAnalysis`), cancelled when its
    library leaves the tree (a left world kept separating, and every join queued another: a test client
    joining four times reached 7.6 GB and the guard killed `@netsmoke`); a **headless client** queues no
    backfill at start (it is a check; it would rewrite the user's CDs), `/cd reanalyse` still does.
- **Runtime** (`CdAnalysisRuntime`, allocation free, env decoded once per block): `Sample(cd, t, out
  level, out kick)` (t = seconds into the file; kick holds the previous frame fading),
  `SectionAt(cd, t, out index)`, `BeatInBar(cd, beatIndex)` (0 = bar start), `SampleBands`, `DropAt` (v2).
- **Playback at runtime**: `AudioStreamOggVorbis.LoadFromFile` on the main thread (header only), on an
  `AudioStreamPlayer3D` in `RadioBody` — the first audio file the game plays; everything else is synthesised.
- **v3/v4 (#1153)**: the singer, the voice/music stems and their mix: `audio/cd-vocal`.
