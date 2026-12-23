# Video effects on the stage screens (#2597)

The mixer effects a show puts on the camera picture of the LED screens. The program view, NDI and the desk's thumbnail stay clean.

- **Which and when**: `ScreenFx.At` (pure, unit tests `ScreenFxTests`): a function of the desk's beat, the seed, section,
  feel, build, drop, so every peer agrees with nothing sent. Mostly clean (60% of bars or more). Moments: drop (4 or 8 bars),
  chorus/peak start, second half of a build, the fill bar of an 8 bar phrase, the top of some phrases. Calm sections, Ballad
  and Jazz, tender/dreamy/melancholic songs: gentle pool only. Each moment has its own pool (no effect in two), stepped by
  the 4 bar slot: never the same twice running. A close shot of the singer caps the mix (`FaceMix`).
- **Drawing**: `ScreenFxPipeline`, one canvas pass at the feed's size (`shaders/concert/fx_{geometry,colour,print,signal,time,frame}`
  + `fx_common.gdshaderinc`). The `time` family keeps 6 half size frames a quarter beat apart. Nothing is allocated with no
  effect on. No `TIME` in the shaders: same numbers, same picture.
- **Effects** (name in lower case is the cue's word): kaleidoscope, mirror, quadmirror, tiles, split, tunnel, fisheye,
  ripple, twirl, zoompulse, droste, mosaic, slices, shatter; duotone, posterize, thermal, nightvision, negative, huecycle,
  solarize, glow, vintage, onecolour, gradientmap; halftone, cmyk, dither, pixelart, ascii, neonedge, hatching, comic;
  rgbsplit, vhs, glitch, scanroll, interlace, crt; echo, feedback, freeze, stutter, doubleexposure, slitscan, smear,
  screeninscreen; vignette, lightleak, letterbox, title.
- **Control**: setting "Concert screen effects" (Off / Gentle / Full); `/concert cue fx <name|auto|off>` and the desk's Show
  tab. On the wire it is a `CueKind.Fx` shot with number 1000 + pick (no protocol change; an older peer ignores it); the
  server keeps it for a late joiner (from the chat or the cue RPC) and sends `auto` to everyone on every `/concert host`, so
  a set hosted again with the same seed does not keep the old pick. `/concert cue fx list` names them.
- **Photosensitivity**: no effect changes the picture's brightness with the beat; `--screenfxcheck` measures flashes (whole
  picture and quarters, 3 a second at most, variants 0.3 and 0.8), the unit tests the director's cuts. From the first flash
  of a strobe to the end of its bar the picture is clean, a held effect too (`ScreenFxInput.Strobe`): solarize, negative,
  dither and the like would make the flashes harder. With the setting Off or Gentle the feeds' level stays steady under a
  strobe (Full keeps the 0.3/1.6 flash). Freeze keeps its one frame: the ring of earlier frames stands still under it.
- **Checks**: `tools/screenfxcheck.sh` (windowed, a minute; sheet in `test_output/2597/screens/`), `--screenfxshots` on the
  real tiles for the screens in the show (`ScreenFxShots`).
- A screen shows the camera only when the desk says so (`LightDesk.Screens`): side screens in groove, chorus and peak (a
  drop), every screen in calm. A screen 15 m wide or more is a centre wall.
- **Only a centre wall** (`LightDesk.WallOnly`): about half of the drops and chorus/peak starts give it the camera, for the
  bars the automatic effect there lasts (`ScreenFx.WallOnCamera`: seed + the moment's start, the same `Moment` as `At`), off
  on a bar line. Not the player's setting, not a strobe. Music sections start on `MusicMoment.SectionStartBar`.
- The desk skips its snare strobe pops while a screen films a big moment (`ScreenFx.InBigMoment`: side screens every one,
  a lone wall those it takes; not the player's setting) or an effect is held: a pop holds the picture clean to the end of its
  bar, and a real song's snare pops in most bars (measured: an effect on 4 of 1115 filmed frames with them). Fill bar, build
  and phrase top effects may still lose to the snare.
- A held effect is at full strength on a close shot too (0.85 for those that would hide the face); automatic ones are
  capped (`FaceMix`).
- The desk's DMX stays on its peer (only an operator's `ShowInput` universes are relayed), so the local setting is safe in it.
- **A held effect** puts every screen on camera (jazz nights too) except in the walk-in and between songs, where
  `ScreenFx.HeldShows` says this peer draws it. An outside console's clip channel is never touched.
- The camera quad is at most 16:9: a wider wall has dark sides instead of a stretched singer.
- The automatic **Title** is left out while the camera on air films a stage screen (`ConcertCameras.ScreenInFrame`): a filmed
  screen shows the title already, and a second one over it read as a mistake. A held cue still shows it.
- Not screen effects, left out: stop motion sets and dioramas (built sets); a true datamosh needs motion vectors (`smear`
  imitates it).
