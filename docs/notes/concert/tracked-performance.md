# A song's tracked performance: the lead as in the video

A CD may carry `<id>.motion` beside its Ogg: the lead performer of a video of that song as **positions only** (joints, mouth,
place on the stage, `src/Audio/Cd/Motion/MotionTrack.cs` has the format), made by `tools/video-track.py`. A show can use it for
the lead's **dance**, **lips** and **place**, each switched on its own; everything not seen, or off, is the game's own.

## Getting one

- With a new song: "Track the performance" at the desk (`new-song`).
- `/concert track [<n | title | #cd id>] <link> [more links]`: tracks a song of the set (without one, the song playing), several clips make one file.
  The first link starts the videos, what is before names the song (`CdMotion.ReadTrack`). YouTube links only (`SongLink.Allowed`, as a burn); a **file**
  (`"C:/my clips/a.mp4"`, quotes for spaces) only offline or from the server's console.
- **Who**: starting is who may burn (`MayBurn`); replacing a track is the show's operator's or an admin's; `/concert track stop [song]` (no song: the one
  playing, else the running job) is who asked, the operator or an admin; `/concert track off [song]` is the operator's or an admin's.
- **One line** for these and `/concert song new` (`new-song`): one job at a time, its limits and order, never two for a song (`ConcertService.Motion.cs`).
  A stop cancels the job's own token in `CdLibrary`: the process tree ends, the folder goes, the song keeps what it had, as after a failure.
- **What everyone sees** (#3126): `ConcertService.TrackOf(cdId)` (`TrackJob`: Waiting, Tracking with percent and step, Stopped, Failed with why) and
  `TracksChanged`, from the `Tracks` RPC (protocol 130): at most once a second, on change, and to a late joiner; ended jobs for 10 minutes. "Tracked" is `CdInfo.Motion`.
- **The videos stay with the song** (`CdInfo.Videos`, `TrackVideo`: link, title, used, why not): written when a run succeeds, links only, 12 at most, checked
  again from disk and wire. Removing the performance keeps them.
- `CdLibrary.Motion.cs` runs it: `python video-track.py <inputs> --song <ogg> --out <file>`, an argument list on a worker, `bin/video-track.py`
  beside an export or `tools/` in the project; without it or Python a line in the chat and nothing else. Progress is `[track] 37% text`,
  each input `[video] {json}` (`video-track`).
  Its working folder and TMP are one temp folder **deleted afterwards**: no video is kept.
- `CdInfo.Motion` (`CdMotion`: SHA-256, size, shares, cameras) is in the CD's list entry, so clients know before fetching. The file goes over the Ogg's
  stream (`AssetKind.Cd`, part 3), is checked against the hash and 6 MB, and a client caches it under a name with the hash. Deleting the CD deletes it.

## Switching

`/concert cue dance|lips|stage tracked|default`, `/concert cue extend on|off` (`MotionUse.Extend`: with the dance, its gaps play the moves
made up from the performer's own, `MotionHas.Guess`, `video-track`; off, the game's dance), or `ConcertMotion.Ask` (the desk): `CueKind.Motion`, kept in the hosted set and sent in `State`
(protocol 125), so a late joiner has it. Default: none. `ConcertMotion.For(cd)` is the file (asking fetches it), `UseAt(stadium)` what is on.

## Playing (`ConcertPerformers.Tracked.cs`, the lead only)

- At the time this listener hears the song. `MotionTrack`'s weight fades each part 0.3 s at a gap; a switch or a duet eases as long.
- **Dance**: `HumanMeshBuilder.Tracked.cs` builds a rig (hands and feet where seen, the figure's own bones between, soles on the deck) and
  mixes it over the default one. While the blocking carries the lead the legs are its steps (`TrackedPose.Legs`); standing feet are held (`FootHold`).
  **A video that shows a hand microphone** (`MotionTrack.HandMic`, #3058, `video-track`): the lead holds the game's microphone in the hand it was seen in
  (`GripId.MicrophoneOther`: the rig's right), no headset. That arm is the tracked one with the fist closed (`SeenMic`); where the hand is near the lips
  while the song is sung, or the grille would go into the head, it goes to the place that has the grille at the lips; in gaps the game's microphone arm,
  mirrored for the right. A change of hands brings both to the microphone before the chest (`MicPass`, 0.25 s each way; the fists overlap for that).
  Else a singer wears a **headset microphone** (`Avatar/HeadsetMic`) for the whole of a song whose tracked dance is on, gaps too, so both arms are the video's
  (`StepHeadset`; between songs they keep what they had). The hand microphone is put away and taken out at the hip as in the Sing emote
  (`DanceParams.Mic` eased, the swap at `MicInHand`). Its boom is laid on the head the look draws (`HumanMeshBuilder.HeadsetLine`), built once a look and
  moved by the head bone. Without the hand microphone's arm over them the game's own moves need easing from one song move to the next (`_songPrev`).
  A duet partner takes the lead back to
  the game's moves. Under a strobe each flash freezes the tracked pose of its instant (`StepPose`), all of it or, in a gap, the game's own strobe pose. A DJ dances it at the decks; the jazz quartet and the other artists never.
- **Hands** (with the dance): `MotionTrack.SampleHands`, how open each is, on the lead's finger bones (`avatar/finger-bones`), eased 0.12 s; not known, in a gap
  or with something in the fist they hang as any other. A file of version 1 (before the hands) still plays.
- **Lips**: `DanceFace.Tracked` over jaw, width, smile and brows; the eyes stay the music's.
- **Place**: `TrackedBlocking`, a blocking like the others, so feet, cameras (`PlanFor`) and lights need nothing special. Laid on the free band
  before the band, scaled down if too wide, held to walking speed. In a gap the lead walks to the plan and back to be there in time; a gap
  too short for both walks (about 8 beats and the way) is spent in place. **A performer who hardly moves** (`MotionTrack.StaysPut`: at least 10 s
  of place seen, 98 % of it within 1 m) never goes to the plan: every gap is spent on the last spot seen, facing the audience, and
  they step to the next one just in time (`TrackedBlocking.Hold`). It is read from the file, so every peer has the same; shares count only what was seen. The other artists step aside of all its width.
- **The track's x is the audience's, the deck's is the artist's** (stage +x is the artist's own right): `TrackedBlocking` turns x and yaw over.

## Checks

`TrackedBlockingTests`, `CdMotionTests`; `--concertmotioncheck --systems ui` (off = a CD with none, on = on the track, gaps, switches, strobe, DJ);
`tools/concertmotioncheck.sh` (switches and file on a remote and a late client; tracking, its status, stop,
failure and videos, with `tools/concerttrack_standin.py` as the tracker: `--trackscript <file>`, command line only, not in an export). `--motionfixture` gives a check's fixture CDs a made-up track.
`--motionfixture file.motion` gives them that one. **Pictures of a real track**: `tools/probe.sh -- --chunks <tiles> --at 2498751,1114890 --concert 5
--time 22 --world fixture --cdfixture song.ogg --motionfixture song.motion --motionshots 20,42.5` (`MotionShots`): the lead at those seconds and the
desk, in `test_output/concert/motion/`, with the lead's state in the log. **Filmed**: `tools/probe.sh --fixed-fps 30 -- ... --nohud
--motionfilm 36-56,162-182` writes a picture of the whole figure and one of the face for each 1/30 s of the song (`film/`, about 1.5 min for 40 s),
to lay the song's sound under with ffmpeg. `--concert 5` has a singer in front, 11 a DJ.

## Seen on a real song (one TV performance, Dec 2026)

- Arms and turn match the video where the body was seen.
- Strobe bursts (25 Hz, 0 to 22 % of the frames of 4 s windows of the last chorus) keep the tracked dance; they took the game's poses before.
- The lead paced at up to 1 m/s under a singer who stood: noise of the depth, taken out by the tracker (`steady`, `video-track`). A file made before that: `--extend`.
- Where the dance was seen but the place was not, the tracked arms go with the game's own walk, which may turn the lead side-on: not for one who `StaysPut` (this song), still so for one who roams.
- Lips against the voice (mouth opening and the level of 300 to 3400 Hz, four parts of 20 to 40 s): within 0.04 s.
- With the microphone in the hand one arm of the dance was lost through nearly all the singing and the mouth half covered: hence the headset. Pictures of
  singing taken before the CD's voice is told from its music show the hand microphone lowered: do not judge by them.
