# Recording the program to an MP4 (#2833)

`/concert record [start [name] [720|1080] | stop | folder]` (alone it toggles), or the desk's Live tab: Record /
"Stop · 1:23"; the folder is in Setup, Video out. Client only, nothing on the wire, so bots have nothing to do with it (an operator's own
files). Keyboard: the command and the desk; pad and VR: the desk's buttons. `ConcertRecorder` (owned by
`ConcertBroadcast`), its sums in `RecordPlan` (unit tested).

- **Picture**: the program viewport at 1080p (default) or 720p, back to 1280x720 after; 30 fps constant. Read back with
  `RenderingDevice.TextureGetDataAsync` (the game never waits for the GPU), `GetImage` without a RenderingDevice.
  `--concertrecordgetimage` forces the latter to compare.
  **One picture a slot** (#3115): the program draws at 30 a second on slots counted from the recording's start
  (`ConcertCameras.FeedPhase`); the recorder reads a picture the frame after it is asked for (`ProgramDrawnAt`), once, at
  the slot of the time it was asked. NDI offers each picture once the same way. A frame drawn late or an encoder behind repeats a picture:
  the frame number comes from the clock, so a freeze never shifts picture against sound.
- **Sound: a clean feed** (#2886), not what the player hears: while recording, `Feed` plays the CD a PA hang has loaded
  once more, plain stereo at full level, on the bus `ConcertFeed` (-80 dB, so nobody hears it), and an
  `AudioEffectCapture` there takes it (effects run before the bus volume; a silent bus still feeds its capture).
  No room, distance, crowd, voices or UI, and my volume, the PA's level and where I stand change nothing; the operator's
  voice/music mix is in. It runs on the song's own clock with no travel delay, so it is in time with the lights in the
  picture. Silence between songs, with the PA stopped and at a show with no CD.
  16-bit stereo at the mix rate. **A surround output runs the capture once per speaker pair**:
  `RecordPlan.Downmix` folds them. The capture sits before the game's own
  limiter and a modern CD peaks over full scale, so `RecordPlan.Mix` has its own (-1 dB, smooth gain).
- **Files**: `user://concert/recordings/<artist>_<date>_<time>.mp4` or the name given, never overwritten. While
  recording, `<name>.video.mkv` (from ffmpeg) and `<name>.sound.wav` (lengths left open in its header); Stop joins them
  (video copied, AAC 192k) and deletes them. On a failure they stay and the message says where.
- **Encoder**: libx264 (veryfast, CRF 19), else libopenh264 (12 Mbit/s at 1080p, 7 at 720p): the release's LGPL
  ffmpeg has only the latter. Hardware encoders are not used. bt709, yuv420p.
- **Ends by itself**: the concert gone for 3 s, 60 minutes, under 1 GB free, ffmpeg dying. Leaving the world or
  quitting finishes the file first (waits up to 15 s),
  and first waits for the readbacks the GPU still owes: one that came after .NET was gone crashed the exit. A rig built again (a set hosted) is followed.
- **The REC mark** (top centre, under the compass) is on the screen only.
- **Check**: `--concertrecordcheck` with `--chunks <main>/terrain_chunks --at 2498751,1114890 --concert 11`, windowed
  (needs `ffprobe` on PATH): frame cost off / 720p / 1080p, both sizes, flashes and clicks for sound against picture, clicks on the Concert and Crowd buses that must not be in the file,
  the files read back. On a profile without CDs: the new set in its 1080p part plays one, and the song's peaks count as clicks.
  `--concertrecordcheck music` on a profile with a CD: 40 s of a real song to listen to, then a recording left running to close
  the window's X on (`close`: that part alone, `closeidle`: without a recording). Look at `recordings/quit.mp4` after it (quit while recording).
