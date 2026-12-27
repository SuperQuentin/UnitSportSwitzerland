# CD vocal: the singer separated, analysed, lip-synced, lit and mixed (#1153)

- **A CD is ready before its singer (#1405)**: the burn stops after the beat analysis and the Ogg, so the
  CD is listed and plays at once; `CdLibrary.QueueVocal` puts it on the backfill, which separates, writes
  the stems and sends the block to every client (`Added`) ~30 s later (centre fallback, 32 GB Windows).
  `CdAnalysis.IsStale` counts a block with no vocal source as stale. Not on a headless client (#1169).
  Waiting for it at burn cost 30-36 s per CD and timed out `radiocheck`, `uploadcheck`, `auranetcheck`.
- **Separation after the burn** (`Audio/Cd/VocalSeparator.cs`, on the backfill worker):
  - With the model: UVR's MDX-Net `Kim_Vocal_2.onnx` (~64 MB) on the CPU through `Microsoft.ML.OnnxRuntime`
    (pinned 1.30.0). **Never shipped**: the weights carry no clear redistribution licence.
    `tools/deploy/get-vocal-model.sh [user data dir]` fetches it into `user://models/` (sha256 pinned);
    `tools/deploy/remote-setup.sh` runs it on the Linux server (folders made by the server user first).
    Run it by hand on a dev machine or a host that burns personal CDs.
  - STFT exactly as the model was trained (torch): n_fft 7680, hop 1024, periodic Hann, `center=True`
    reflect padding, channels L re, L im, R re, R im, lowest `dim_f` (3072) bins, the three lowest zeroed;
    chunks of hop x 255 samples, n_fft/2 trimmed each side, no overlap (UVR's demix). 7680 is not a power
    of two: a Bluestein transform on `Audio/Fft`, both channels in one complex FFT split by symmetry,
    frames on all cores. The network answers the vocal's spectrogram (not a mask).
  - Speed (12 threads, ONNX on all cores but two): a 160 s song in ~110 s (network ~94 s, transforms ~15 s).
  - Without the model (phones, a host that never fetched it, a model that throws): a centre-panned
    150 Hz..4 kHz mask from left/right likeness. Worse (octave errors 10 % vs 0.7 % of frames), never nothing.
- **Analysis** (`VocalAnalyzer`, pure C#, linked into the tests): 10 ms frames of the 22 kHz vocal: RMS,
  300 Hz..4 kHz log flux (syllables), F1 (300..900 Hz) vs F2 (1.5..3 kHz) energy (the vowel), YIN pitch
  (70..1000 Hz, difference by FFT correlation), the **first formant** (the low band's envelope peak,
  250..1100 Hz box-smoothed over 200 Hz so harmonics do not pass for formants, lowest peak above 55 %
  of the band's maximum; 300 Hz closed .. 800 Hz open, median-3 smoothed, the mouth's aperture) and the
  **3..8 kHz burst** (a consonant's bite); boiled down to 20 Hz. Gate 5 % of the track's loud vocal.
  Melody: phrases (gaps <= 0.25 s bridged), rises/falls >= 4 semitones over 0.5..8 s, long notes within
  1 semitone for >= 1.2 s, vocal entries after two bars (at the CD's bpm) without voice.
- **`CdAnalysis` v4**: `voc` base64 20 Hz x 6 bytes (level, syllable, vowel 0 oo..255 ee, MIDI pitch,
  0 unvoiced, aperture 0..255, consonant 0..255), `vs` the source (`Kim_Vocal_2` or `centre`),
  `rises`/`falls`/`holds` (start/end pairs), `vin`, `st` stems written. The runtime reads the stride
  from the version, so a v3 block (4 bytes: no aperture, no consonant) still plays while its CD waits
  for the backfill; a CD analysed with the fallback is stale once the model is here. Runtime:
  `CdAnalysisRuntime.SampleVocal` (4-lane and 6-lane forms), `MelodyAt` (rise ramps through a run and
  lets go over 1 s), `MelodyMoment.Of` (`ConcertMusic.cs`).
- **`/cd`** (`CdCommand`, `CdLibrary.Command`): `/cd analysis` counts the CDs per analyser version and
  vocal source, with the queue; `/cd reanalyse [stale | all | <id>]` queues them on the backfill (admin
  online; `all`/an id force a current CD, e.g. after the model arrived). Online it acts on the server's
  library; a client's personal CDs are backfilled at its start.
- **Lip sync**: `DanceFace.Sing(ref face, voice, syllable, vowel, amount, aperture, consonant)` (jaw on
  the voice and its syllables, Wide from the vowel). With a v4 block the **aperture** owns the jaw: it
  stays open through a held note (the level's guess used to fall back between the syllables), an "ah"
  is wider than an "ee"/"oo", and a **consonant** burst presses the lips together for an instant.
  Without it (v3) the level is expanded (`level^0.6`, a verse at a third of the chorus opens the lips),
  a held note keeps 55 % of the full jaw, and the vowel sets the aperture. The face reads
  `CdAnalysisRuntime.LipLead` 20 ms ahead so the analysis frames and the ease do not leave the mouth
  behind the voice; the shader opens a small jaw non-linearly (`jaw^0.75`) so even a held note is a
  real opening, not a line. Singing is effort: the brows lift and the eyes narrow a little with the
  voice. The song's mood (`audio/song-mood`, #2501) sets the eyes, brows and smile first, the lips on top. The concert's lead artist (`ConcertPerformers`, artist 0, centre stage)
  sings at the **listener's** song time (`ConcertRig.HeardSongTime`: the loudest hang's delay, eased, #2501),
  through a `FaceAnimator` at `LipEase` 50/s. Dancers (`RadioGroove.Voice/Syllable/Vowel/Aperture/Consonant` ->
  `DanceHearing`): a singer personality mouths every line, others the chorus at full voice and a
  half-size mumble the rest. `--vocalstem` writes the lanes to CSV (now t,level,syllable,vowel,pitch,aperture,consonant).
- **Lights** (`LightDesk`): a rise lifts the washes and beams up to 25 deg and warms them (fall: down,
  cool); a long note or a vocal entry (fading over 4 s) puts the front spots on the singer
  (`OnSinger`). A build or the 2.5 s after a drop own the rig: the melody waits.
- **Debug**: `/concert debug` window: voice and melody lanes, a line with the note, run, long note,
  spot and vocal source; runs (orange up, blue down) and long notes (white) under the song strip.
- **Stems and the voice/music mix**: the burn writes `<id>.voc.ogg` (the vocal, stereo) and
  `<id>.inst.ogg` (the mix minus it) beside the CD (`CdBurner.StemPath`), deleted with it.
  `RadioSpeaker.Voice/Music` (0..1): at 1/1 the CD plays as burnt; otherwise the stems play in one
  `AudioStreamSynchronized` (sample-locked, a level per stream, changed live), fetched lazily over
  `AssetKind.Cd` with `TileId.N` 1 (voice) / 2 (music), cached beside the CD (protocol 48). The CD
  plays on while they arrive; a server without them leaves the CD as burnt.
  - Who sets it, everyone hears it: a world radio's owner (the thrower; anyone for an unowned one),
    `RadioBody.Mix` replicated, `RadioManager.SetMix` checked on the server; the hand's radio and the
    car stereo, `FootPlayer.RadioMix` (the driver's), carried across a throw/pick-up; a parked car
    plays as burnt. Radio panel: Voice and Music faders under the volume, greyed with a reason.
  - Concert: `CueKind.Voice/Music`, `/concert cue voice|music <0..1>`, the desk's two faders (sent on
    a drag's end and on each pad/keyboard step), `ConcertMusic.Mix` on every hang.
- **Checks**: `--beatcheck` (also the model STFT round trip and the centre fallback,
  `VocalSeparator.SelfCheck`); `--vocalstem <audio file>` separates a real song both ways and writes
  WAVs and CSV lanes to `test_output/vocal/`; unit: `VocalAnalyzerTests` (pitch, holds, runs, entries,
  `/cd` parsing), `DanceFaceTests` (lips on the voice).
- **Not done**: movie recordings (`ActorIo`) do not record `RadioMix`; the church radio has no mix; the
  concert desk's faders do not show a mix set by chat.
- **Client thread budget (#1414)**: a burn's separation uses `VocalSeparator.Threads` (cores / 4, 1..4; the dedicated server keeps all but two) for ONNX and the STFT `Parallel.For`, on a below-normal worker, so the radio's audio thread does not underrun. A client that is online (`!Owns`) never burns its default/fixture queue nor runs the analysis backfill (queues kept, resumed offline); a personal CD it asks for still burns.
