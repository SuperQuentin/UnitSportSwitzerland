# Video to moves (`tools/video-track.py`)

Turns video of a performer into **positions only**, never a picture: joints, mouth and place on the stage of the lead, 25 a second,
in the `.motion` format of `src/Audio/Cd/Motion/MotionTrack.cs` (its summary is the format and the axes). The game fills what is
missing with its own moves and lips.

    python tools/video-track.py clip.mp4 [clip2.mp4 ...] --song song.ogg -o out.motion --sheet
    python tools/video-track.py --get-models      # once: MediaPipe pose and face models into ~/.cache/refsheet, nothing else downloads
    python tools/video-track.py --selfcheck       # under a minute, needs no model

Needs ffmpeg, and Python with mediapipe, opencv, numpy, Pillow. A link needs yt-dlp; its video is deleted afterwards. Progress is
`[track] 37% what`, a failure is one line and exit code 1. Beside the file: a `.txt` report (what was kept, and why the rest was not),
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
  for it, a TV studio still came out 14 m deep). Hardly any camera was recognised again in the concert: each shot hangs on its two cuts.
- About 1 s of work per second of 1080p on 4 processes, up to twice that on a busy machine.
- **MediaPipe sends usage statistics to Google** (seen: a connection to a Google address each run, no switch in the Python API).
  `video_track/quiet.py` gives the process a dead proxy before it loads, checked on Windows with `netstat`; on Linux and macOS untested.
  `tools/refsheet` loads MediaPipe without it.
