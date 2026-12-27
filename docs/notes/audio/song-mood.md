# Song mood: how a section feels, read from the analysis a CD already carries (#2501)

- **What**: `SongMood(Valence -1 sad..+1 happy, Energy 0..1, SongFeel)`, `SongFeel` = Neutral, Joyful, Euphoric, Tender,
  Melancholic, Intense, Dreamy, Calm (append only). The music's mood, leant by the words where the CD has a lyric timeline
  (`lyric-mood`, phase F; only words say Calm). Read with `SongMoodReader.At(cd, songT)` (`MusicAt`: the music alone)
  (`Audio/Cd/SongMoodReader.cs`); the maths is pure, `SongMoodMath` in `SongMood.cs`
  (tier 0, `SongMoodTests`).
- **From the existing analysis, no version bump, no re-analysis**: per section of `CdAnalysis` (a CD with no sections is
  one section): mean loudness and bass (`env`, `bands`), brightness (centroid), the tempo (`HardDance.Tempo` on a hard
  song), the section kind, rises/falls per second and the share on long notes (`rises`/`falls`/`holds`), a drop or a
  build in it, and the **sung pitches' major/minor**: the vocal lane's MIDI pitches (level-weighted) fold into a 12-bin
  pitch-class histogram, correlated with the 24 Krumhansl-Schmuckler key profiles; mode = best major minus best minor
  correlation, trusted by how long the voice was on a pitch (5 s = full) and by how key-like the histogram is. A section
  with under 2 s of voice reads the key from the whole song's histogram; with none (no vocal, a v3 block, an
  instrumental) the valence rests on brightness, tempo, form and the climb, a little less sure.
- **Valence** = key mode (0.55 at full trust) over brightness, tempo, section kind, melody climb; a drop adds. **Energy** =
  loudness, bass, tempo, kind (calm .15 .. chorus .95), drop/build. **Feel**: Euphoric (energy >= .72, valence >= .12),
  Intense (energy >= .65 otherwise), Melancholic (valence <= -.2), Joyful (valence >= .2, energy >= .4), below energy .42
  Tender (valence >= .12) or Dreamy, else Neutral. Thresholds tuned on synthetic songs only (`--beatcheck` "mood" line,
  `SongMoodTests`); retune on real CDs.
- **Cost**: the section table (`CdAnalysis.MoodTable`, never stored or sent) is built once on the first read; a read
  allocates nothing. It eases over 2 s (smoothstep) from the section before, the feel switching halfway, and inside a
  section follows the moment's loudness (20 %) and the melody's climb a little. `SectionFeel` is the steady section feel
  the move picks read (`RadioBody.SectionOfBar` -> `DanceSlotMusic.Feel`).
- **Uses**: `DanceFace.Mood` (faces of dancers, `FootPlayer.DanceFaceNow`, and the concert's lead artist, `ConcertPerformers.Sing`):
  tender = soft half-open eyes and a small smile, melancholic = sad (raised, frowned) brows and the eyes closing on a long
  note, euphoric = a wide grin (sparkle or content arcs on the kick), joyful = bright smile, intense = squint, furrowed
  brows, effort on the jaw, dreamy = a drifting half-lidded gaze, calm = the Calm face (lids lowered, small closed smile). Three looks per feel, picked by the dancer's seed and the
  phrase (two bars), so it never stays on one. It is applied **before** the lip sync, which owns jaw and lip width
  (`DanceFaceMoodTests`). `DancePick` weights the moves by feel (`DancePick.FeelWeight`: the happy ones the big moves, the soft ones
  the gentle ones); the artists' body energy (`DanceParams.Level`, 3 steps so the pose cache holds) comes from it too.
- **Not done**: real-CD retuning of the thresholds. (The lead turning to a player on stage and the spotlights are in `concert/sing-along-stage`.)

- **Real library table** (`--cdtable <copy of the cds folder>`, read only): 257 sections of 31 CDs read Dreamy 55, Neutral 71, Joyful 42, Tender 44, Melancholic 18, Euphoric 15, Intense 12; tempo reads slow below 105 bpm (was 95: the slow Chess beat and the 92 mashup read bright).
