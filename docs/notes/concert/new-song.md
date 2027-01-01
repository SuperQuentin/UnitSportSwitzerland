# New songs from the desk (#3000)

The Songs tab's **New song**: a YouTube link or an audio file of this computer becomes a CD of the server's library,
joins the set ("Add to the set", on) and has its performance tracked ("Track dance and lips", off). Files:
`ConcertDeskUi.NewSong.cs` (the fields), `ConcertService.NewSongs.cs` (the server's queue), `Audio/Cd/NewSong.cs` and `SongLink.cs` (pure: the request, its faults, links).

- **Command**: `/concert song new <link> [set] [track [video links]]`, the same thing typed. No video link: the song's own video is tracked. An audio
  file has no picture, so tracking one needs a link. A file's path works offline and from the server's console only.
- **Links** are cut to `https://youtu.be/<id>` by the desk: several must fit a chat line (240), and a playlist or start time goes. `yt:<id>` is read as that link too (`SongLink.Expand`, as by `/concert track`, `desk-tracking`).
- **A file online** is `/concert song new upload [set] [track <links>]`, then the ordinary upload (`CdUpload`: 20 MB, virus scan). No RPC was
  added: the server ties the player's uploads to the `upload`s they announced, in order; one refused or never come (10 minutes) is dropped (`CdLibrary.UploadFailed`). A clean upload now waits for the
  burner; it was refused and deleted when another CD was burning.
- **Queue** (server only): 12 songs, 6 a player; one burn at a time and one a minute each (the library's own rules), one video at a time.
  The video starts right after the burn, beside the separation of the CD's singer, when 8 GB are free (`NewSong.TrackBesideSeparation`;
  `/proc/meminfo` MemAvailable, Godot's "free" elsewhere), else after it. Who waits is told once on the desk's bar. `/concert track` of a song
  already there waits in the same line, in the place of one still waiting for that song, and every job's status goes to everyone (`tracked-performance`).
- **Who**: burning is anyone's who may burn (`MayBurn`); `set` is the operator's or an admin's, asked again when the burn ends (the show may have changed hands).
- **What is said**: the burner's, the upload's and the tracker's lines go to who asked (`CdLibrary.BurnStatus`), read by `BurnProgress` for the
  desk's bar and the radio's; the chat says what became of the song.
- **Tracked is not switched on**: the dance, lips and place are the switches of Setup, Singer's moves (`tracked-performance`).

## The tracker on a server

`CdLibrary.TrackerMissing` says at once when it is not there; the song is then added without. A release ships the scripts in `bin/`
(`video-track.py`, `video-look.py`, `video_track/`), not Python. On the server's machine: `TRACKER=1` in `tools/deploy.env` and `tools/deploy-linux.sh --setup`, or
`tools/deploy/get-video-tracker.sh` as the server's user (on Windows in Git Bash, for a game played on that PC too; a Python in `user://tracker`, tried before `python` and `python3`; about 1 GB). ffprobe
is needed too: it comes with a system ffmpeg, not with the release's.

## Checks

`NewSongTests`; `--concertdeskcheck newsong <audio> [video]` (arguments of `--concertdeskcheck`, `concerts`; with a video the real tracker runs, minutes);
`tools/concertsongcheck.sh`: A uploads a song into the set, B holds it and hears it, and B is refused `set`. A real link needs the internet: by hand.
