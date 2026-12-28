# Singer's moves on the desk (Setup)

A CD can carry a performance tracked from a video of the real show (`MotionTrack`: joints, lips, place on the stage, camera
shots; positions only). The page says what the song playing has, switches each part between it and the game's own, and
plays it live. Files: `ConcertDeskUi.Tracking.cs` (the page), `MotionView.cs` (`MotionView` the picture, `MotionStrip` the song).

- **Data**: `ConcertMotion.For(song)`, asked four times a second while the page is in front (asking starts the fetch). Null is
  both "none" and "on its way", so the text says both and names `/concert track <link>`.
- **Shares** are of the song: a track shorter than the song counts for less (`DanceShare` x track / song length).
- **Switches** (Dance, Lips, Place on stage): an On / Off button each, showing `ConcertMotion.UseAt`, sending `ConcertMotion.Ask`. What was
  asked stays shown 1.5 s while the server answers, then the truth. A part with no data is disabled, the reason under it.
  Keyboard and pad focus and VR's panel are the desk's own; no new key.
- **Another video**: Paste link sends `/concert track <the copied link>` for the song playing.
- **Fill the gaps**: the fourth switch, only of use with Dance. Its share is what was made up, told apart from what was seen; the picture says
  "Extended (made up)" and draws it fainter, the strip has it paler in the dance row. A track without any disables it.
- **Held**: the stage pane of a performer who `StaysPut` says "Held (they hardly move)" in a gap and draws the spot fainter; the strip stays empty there.
- **Time**: `ConcertRig.HeardSongTime()`, the song as this listener hears it, the same clock the artists are posed on.
- **As the audience sees it**: the figure faces the viewer, so author x goes to the screen unmirrored: x < 0 (the joints named L, the
  person's own right) on the left. The body's turn is only in the plan's arrow. Plan: audience at the bottom, +X right, +Z down.
- **States** are the data's: Tracked, Fading (the drawing fades with the sampled weight), Default (not seen here); "switched off"
  is added when the show does not use the part. The picture shows the track either way, to judge it before switching it on.
- **Cost**: `MotionView` redraws only on screen and when the time moved, from arrays it keeps; label text is set on a change of state.
  `MotionStrip` works its spans out once per track and draws once; the playhead is a node that moves. The trail is read back from the
  track (3 s), so it is right after a jump in the song.

Check: `--concertdeskcheck tracking` (with the arguments of `--concertdeskcheck`, `concerts`; it also runs in the whole check): no
track, a `MotionTrack.Synth` at 5 s, 9.9 s and 11 s through `ConcertDeskUi.Preview`, the switches, the strip, and windowed the page at
1280x720, 800x600 and 1920x1080 (`test_output/concert/desk_tracking_*.png`). The picture's states need a window: nothing draws headless.
