# Music on arrival (#3295)

`src/Audio/Arrival/`: after a long way up, the view opens and a piece fades in with a small title. The client's own
affair: no RPC, no key, no item. Bots: n/a.

## Rules (`ArrivalTrigger.cs`, pure, `ArrivalTriggerTests`)

- Sampled once a second from `ArrivalMusic`. Effort since the last piece: 150 m climbed (steps under 2 m are noise)
  or 1.5 km covered, on foot (walking, climbing, swimming), skis, snowboard or a bicycle. A car, a lift, a train, a
  passenger seat adds nothing, and 500 m of it forgets what came before. A jump (a teleport, a respawn, or the
  teleporter's own event) starts the effort again. One piece per 12 minutes.
- The view: a pass, a summit, a lookout tower or a viewpoint of the POI catalogue close by; or a crest (the ground behind is not
  clearly above the eyes) with five of seven directions over 100 degrees ahead falling 8 m at 150 m and 25 m at
  400 m, nothing over eye level at 800 m, and no tree or wall within 80 m before the eyes (trees from their data,
  `TreeColliders.Screens`: crowns have no collider and trunks are thin and near only; a level ray for walls: the
  ground alone fired inside the forest above Lavaux and facing a wall in Lausanne; a named place is not looked at). 22 heights of the loaded ground a second, only while an effort is made.
  A crest does not count while a pass or summit is ahead (within 60 degrees), under 1.5 km and over 20 m higher: the
  walk is not there yet (found on the way to Savoleyres).
- Title: the nearest pass, summit or tower within 150 m and 40 m of height (else the nearest viewpoint), and its
  height; without one, the height alone. 7 s, top centre in the stamp toast's place, after that toast (an arrival is
  often a new stamp); given up after 20 s. Higher up lie the compass's marker names and the quest toasts.
- Silent, or fading out over 3 s: a radio, car stereo, concert, venue or film heard (`MusicFocus.Focus`), a fight
  (`InCombat`), a match, indoors, a vehicle, a cutscene, the setting off. A silenced arrival is not used up.
- Setting "Arrival music" (Audio tab, on), at the Music slider's level (bus `Music`).

## The pieces (`ArrivalPieces.cs`)

Original, written for the game: "The Col" (D major, 72 BPM, 87 s, by day), "Vesper" (G major, 3/4, 66 BPM, 85 s,
17:00 to 06:00), "Firn" (F lydian, 60 BPM, 79 s, above 2300 m). Strings, bass, harp, flute, a soft horn under the
second section, a small reverb; 22 050 Hz stereo, rendered on a worker (some seconds) and cached (about 7 MB each).

A bar is a chord and its melody ("F#5:2 A4:1 r:1"); `ArrivalPiecesTests` holds every note in key, the bars whole,
each bar opening on a chord note, and the render's peak, RMS, DC and spectral balance.

## Checks

- `tools/test.sh unit`: `ArrivalTriggerTests`, `ArrivalPiecesTests` (`ArrivalMusicTests.cs`) (the numbers are in the test output).
- `--arrivalmusiccheck --world fixture --chunks fixture:summit --systems ui,physics,audio` (quick): walks up the
  course's round hill; once on top, not in the cooldown, not after a jump or a car, not with a radio; writes
  `test_output/arrivalmusic/*.wav` with the render times; windowed it saves the title's screenshot.
- `--sounds,check`: the pieces are the "Arrival music" set.
- Real tiles, read by a person (`ArrivalTour.cs`): `--arrivalmusiccheck --arrivaltour <file> --chunks <leaves> --at E,N`
  walks each line `label;startE;startN;goalE;goalN[;rec][;radio]` and says where it started, with a picture; `rec`
  writes the game's whole sound to `test_output/arrivalmusic/real_<label>.wav`. Then ambience alone and a radio at
  3 m, for the levels. At the default volumes the piece is about -26 dBFS RMS, a radio at 3 m -28, a summit's
  ambience -51. Run it with a scratch `APPDATA`; `--audio-driver Dummy` keeps it quiet and still mixes.
