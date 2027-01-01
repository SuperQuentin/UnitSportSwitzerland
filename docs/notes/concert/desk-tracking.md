# Tracking a song on the desk

A CD can carry a performance tracked from a video of the real show (`MotionTrack`: joints, lips, place on the stage, camera
shots; positions only). A song of the set has a **tracking page**; Setup > Singer's moves keeps the switches of the song
playing. Files: `ConcertDeskUi.Track.cs` (the page), `TrackPage.cs` (its words and rules, plain C#, unit tested),
`ConcertDeskUi.Tracking.cs` (the switches), `MotionView.cs` (`MotionView` the picture, `MotionStrip` the timeline).

## The page (#3126)

- **Opening**: **Tracking** in an opened song of the set (again: closes), or Setup > Singer's moves > **See the tracking**
  (the song playing). It stands in place of the library, the set stays in sight. The back arrow, Esc and pad B go back, the
  focus on that song's Tracking button (one column: back to the set side). It closes when its song leaves the set or library.
- **Status**: Not tracked, Waiting its turn (place in the line), Tracking (percent, step, bar), Tracked (videos used),
  Stopped, Failed (reason), from `ConcertService.TrackOf` and `CdInfo.Motion`, read four times a second. The percent, or
  "waiting", is also on the song's row in the set (no row rebuild).
- **One button**: Start tracking, Stop, Track again (`/concert track #<id> <links>`, `stop #<id>`). On a tracked song Track
  again waits for a changed list; after Stopped or Failed the same list can be sent again. **Remove tracking** asks first
  (`off #<id>`). Greyed with the reason as the server would refuse (`TrackPage.Refusal`), the reason also in the status line.
- **Videos**: a draft list per song, kept while the desk is open, dropped once it equals the server's (`CdInfo.Videos`).
  Add checks `SongLink.Allowed`; 12 at most. Locked while waiting or running. After a run each says Used, or Not used and why.
- **12 fit a server's chat line (240 characters)**: the page sends `yt:<id>` for `https://youtu.be/<id>`
  (`SongLink.Wire`; the server expands it where it reads the command, so only full links are stored or sent on). Only odd
  links with no video id stay long, and the page refuses one that no longer fits. Alone, the line goes to the game's own
  `ConcertService`, without a limit.
- **Moves** (what a tracked song opens on): `MotionView` and `MotionStrip` under it (dance, lips, place, shares, playhead).
  The song playing: both follow the music, nothing to press. Another song of the set: play / pause previews it without
  sound, for this player only (a clock of the desk's own, nothing sent), and a click, drag or left / right on the timeline
  picks the moment. A track not on this machine yet says it is being fetched (`ConcertMotion.For` starts the fetch).

## The switches (Setup)

Dance, Lips, Place on stage and Fill the gaps: an On / Off button each, showing `ConcertMotion.UseAt`, sending
`ConcertMotion.Ask`. What was asked stays shown 1.5 s while the server answers. A part with no data is disabled, the reason
under it. Shares are of the song: a track shorter than the song counts for less.

## The picture

- **Fill the gaps**: only of use with Dance; the picture says "Extended (made up)" and draws it fainter, the timeline has it
  paler in the dance row.
- **Held**: the stage pane of a performer who `StaysPut` says "Held (they hardly move)" in a gap and draws the spot fainter.
- **As the audience sees it**: the figure faces the viewer, so author x goes to the screen unmirrored: x < 0 (the joints named
  L, the person's own right) on the left. The body's turn is only in the plan's arrow. Plan: audience at the bottom, +X right,
  +Z down.
- **States** are the data's: Tracked, Fading, Default (not seen here); "switched off" is added when the show does not use
  the part. The picture shows the track either way, to judge it before switching it on.
- **Cost**: `MotionView` redraws only on screen and when the time moved, from arrays it keeps; label text is set on a change.
  `MotionStrip` works its spans out once per track and draws once; the playhead is a node that moves. The trail is read back
  from the track (3 s), so it is right after a jump in the song.

Check: `--concertdeskcheck tracking` (with the arguments of `--concertdeskcheck`, `concerts`; it also runs in the whole
check): the switches, then the page on made-up jobs (`FakeJob`, `FakeCd`, `Captured`): every state, the list and its limits,
what Start / Stop / Remove send, the preview, Back, one column; windowed `test_output/concert/desk_track_*.png`. The
picture's states need a window: nothing draws headless.
