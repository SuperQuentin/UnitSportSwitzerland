# Video to moves (`tools/video-track.py`)

Turns video of a performer into **positions only**, never a picture: joints, mouth and place on the stage of the lead, 25 a second,
in the `.motion` format of `src/Audio/Cd/Motion/MotionTrack.cs` (its summary is the format and the axes). The game fills what is
missing with its own moves and lips.

    python tools/video-track.py clip.mp4 [clip2.mp4 ...] --song song.ogg -o out.motion --sheet
    python tools/video-track.py --get-models      # once: MediaPipe pose, face and hand models into ~/.cache/refsheet, nothing else downloads
    bash tools/deploy/get-video-tracker.sh       # or all of it at once, Python packages too, where the game looks first (Windows: Git Bash)
    python tools/video-track.py --selfcheck       # under a minute, needs no model

Needs ffmpeg, and Python with mediapipe, opencv, numpy, Pillow. A link needs yt-dlp; its video is deleted afterwards. Progress is
`[track] 37% what`, a failure is one line and exit code 1. For each input, one line the server reads (`CdMotion.TryVideo`, #3126):
`[video] {"i": 0, "used": false, "title": "...", "why": "the sound is not this song"}`; the title is yt-dlp's, empty for a file. Beside the file: a `.txt` report (what was kept, and why the rest was not),
`--sheet` a `.jpg` of about 1500 tokens, `--preview` an `.mp4`; both are drawn from the file, on black.

## How

Parts in `tools/video_track/`. `detect` is the only one that sees pictures; its detector can be replaced (`synth.Fake`).

1. **Song** (`sound`): rises in 24 bands slid over the song. Under 0.5 confidence, or a song that repeats exactly, the clip is left out: `--offset` says it.
2. **Shots** from `video-look`'s cuts. First pass: everybody every 8 frames, and the camera's movement from the background.
3. **Lead** (`lead`): people are joined into tracks in a shot. The lead is who is big, central, singing, and looks like themselves in
   the five most alike other shots (Lab colours of top, legs, hair, face). Crowds are many alike, so they are refused. Wrong person: `--person 1:20,0.5,0.4`.
4. Second pass: the lead only, every frame, body and face enlarged.
5. **Body** (`body`): directions put on the game's bones, lowest foot on the floor, clear hops kept, One-Euro both ways (no lag).
6. **Stage** (`stage`): a camera has a turn, a place and a lens. At a cut the lead is in one place facing one way; all cuts together
   give the cameras, the most frontal one is the reference. Pans and zooms are taken out first.
7. **Clips** are merged by quality with a price on changing, so sources do not flicker.

8. **Standing** (`steady`): depth is read from how big the lead looks, so a few per cent of size is a metre to and fro. The place is the fewest
   spots that keep all that was seen within 3 times the track's own jitter (across and in depth apart, 0.2 to 1.6 m), with walks between.
   A clean track keeps its walks; where depth is noisy, a real move in depth smaller than that is lost. TV performance: 29 m of
   walking (after smoothing) in 46 s became 1 m; its jitter was 4 cm across and 52 cm in depth. `--extend` does it, and the arms, to a finished file too (not the hands: they need the video).
9. **Arms** (`arms`): the body model throws a wrist or an elbow off for a frame or two (hands up to 23 m/s). What goes and comes back within 7
   frames is drawn over; a change that stays is spread over as many frames as an arm needs at 5 m/s. The other frames are untouched. A real hit faster than that is slowed.
10. **Hands** (`hands`): each hand is cut out standing up and read by the hand model; fingertips against knuckles from the wrist is 0.85 to 1.25 for a
   fist, 1.4 to 2 for an open hand. A reading away from the wrist is refused, the median of 0.4 s counts, holes up to 1 s are closed. Not known is said
   so (0 in the file). Without `hand_landmarker.task` everything else still works. Made up moves take the hands of the stretch they come from.
11. **Hand microphone** (`mic`, #3058): no model knows one, so it is read off the second pass, close-ups included: a closed hand just under
    the mouth (in face heights: below -0.15 to 1.1, aside under 0.9), in runs of 1 s or more (holes of 0.4 s closed), over at least 35 % of the
    singing where a mouth and a wrist are seen, and 4 s all together. Then the whole track gets `MicL` (16) or `MicR` (32) on every frame,
    the hand of the last such run; else nothing (the game's headset, as for files made before). The report says which in one line with the share.
    A brushing hand, a hand on a headset (beside the mouth, not under), an open hand before the chin: not one (`--selfcheck`).
    **Calibration is thin**: one real video (TV playback with no microphone: 2 % over 40 s judged) and the game's own hand-mic singer
    filmed (60 % over 8 s; its headset singer 0 %), which set the sideways limit; no real video with a hand microphone yet.
12. **Gaps in the dance** (`extend`): see below. `--no-extend` leaves them empty; `--extend old.motion --song song.ogg -o new.motion` only does this step.

## Gaps filled with the performer's own moves

- Each gap is played from kept stretches of the same song, at most 8 s from one place. The place is chosen by its sound (4 s of the
  `sound` bands slid over the song), so a chorus takes the moves of the other chorus, on the beat. The start pose and how often a
  stretch was used count too. Joins are evened out over 10 frames.
- Body only. Lips and place are never made up. Needs the song's sound, and one kept stretch of 1.2 s.
- Frames are flagged `Guess` (8), **never** `Body`: shares, desk and game tell them from what was seen. Confidence is half the likeness.
- **It is plausible, not accurate.** Real stretches of 3 s hidden and guessed (`extend.hidden`, one song, 22 stretches), elbows and
  hands off by: 23.0 cm guessed, 30.7 cm any other stretch, 22.5 cm the performer's average pose held still. So the sound picks better
  than chance, and what is gained over standing still is movement, not closeness to what was really danced. The two song parts
  that sounded most alike (0.9) were still 25 cm off: this singer does not repeat a fixed choreography. The self-check has a dance that does.

## What is kept

Body, lips and stage are judged apart, at least 0.7 s long, holes up to 0.2 s closed, and drawn over a cut when both sides agree.
With only the legs out of the picture, torso and arms are kept on plain standing legs, at lower confidence; `--full-body` drops those.
Lips need a face over 34 px, less than 49 degrees from the camera, with nothing in front of the mouth.
No stage where the camera's movement is not known (black background, flashes in a pan) or no cut ties it in.

## Seen on real video

Share of the video kept (Dec 2026), judged by eye on drawn-over frames, not against a measured truth:

| Video | body | lips | stage |
|---|---|---|---|
| TV performance, one singer, slow cuts, 234 s | 35 % (7 % with `--full-body`) | 79 % | 20 % |
| Stadium concert, many dancers, a cut every 1.2 to 2.5 s, three parts of 60 s | 7, 8, 15 % | 14, 15, 20 % | 2, 3, 10 % |

- In the concert the lead is somewhere else or tiny in most shots. In one part looked at shot by shot, 2 of 18 chosen people were dancers
  dressed alike; `--person` (more than once if need be) helps. Costumes that change inside a clip: give it as two clips.
- Black on black: arms of a silhouette are missed. Brightening the picture first made it worse (more phantom people).
- Depth on the stage is the weakest number: a camera that travels while it zooms reads as the lead walking to or fro (7 % was refused
  for it, a TV studio still came out 14 m deep before `steady`). Hardly any camera was recognised again in the concert: each shot hangs on its two cuts.
- Hands (the TV performance): known in 85 % of the body kept. Laid over 40 frames the clear ones are right but for a few: a fist seen from behind or
  a blurred hand can read as open for 0.3 to 0.5 s.
- Its worker processes are spawned, never forked: a fork on Linux waited forever on OpenCV's locks (`clip.workers`).
- About 1 s of work per second of 1080p on 4 processes, up to twice that on a busy machine.
- **MediaPipe sends usage statistics to Google** (seen: a connection to a Google address each run, no switch in the Python API).
  `video_track/quiet.py` gives the process a dead proxy before it loads, checked on Windows with `netstat`; on Linux and macOS untested.
  `tools/refsheet` loads MediaPipe without it.
