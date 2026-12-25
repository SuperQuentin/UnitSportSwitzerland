# Studying a video for few tokens (`tools/video-look.py`)

- `python tools/video-look.py <video>` writes `test_output/video-look/<name>/`: `report.md` (tempo, drops, a table of the
  song's parts with brightness, light colour, movement, cuts and light hits a minute), `timeline.png` (read it first),
  overview sheets, and one burst of close pictures for each moment worth it. Open only the images you need: the report
  gives each one's tokens. `--budget 6000` for less (default 12000), `--from 1:20 --to 4:00` for a part.
- Then look closer: `--at 1:20-1:22 [--count 16]` is one sheet over that span, `--frame 1:21.4` one large picture.
- **Where it looks closely comes from the sound first**: `tools/VideoLook` links the game's own CD analyser
  (`BeatAnalyzer`, no engine) and reads a long recording in overlapping 4-minute windows, each on its own tempo. A drop
  is then moved to where the bass really returns, since the analyser puts it on its bar grid (0.47 s off on the test show).
- **Lifts**: much louder than the 4 s before, and it stays: the band coming back in. A live song has these where a club track has
  drops (Désenchantée at the Stade de France: no drop, a lift at 9:30.5, on the camera cut).
- The picture is scanned at 64x36, 25 fps: light hits, strobes (8+ turns a second), blackouts, colour changes, movement
  and camera cuts. A cut changes the layout and stays changed; a flash changes the brightness and comes back.
- Limits: a strobe above 12 flashes a second is not seen; a drop needs a build whose bass drops out; tempo may read half.
  Checked on a made-up show with known times, a 1986 TV song and an 11 min stadium song (463 cuts, strobes near 12 Hz
  confirmed by eye and by the brightness of each frame).
- An 11 min 1080p VP9 video takes ~50 s the first time; the scan is kept (`scan.npz`), so another `--budget` is quick.
- Git Bash breaks `/c/...` paths with accents: write `C:/...`.
- An image costs `ceil(w/28) * ceil(h/28)` tokens; sheets are 1456 px wide.
- Needs ffmpeg, the .NET SDK, numpy and Pillow.
