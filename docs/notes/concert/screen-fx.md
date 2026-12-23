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
  server resends it to a late joiner.
- **Photosensitivity**: no effect changes the picture's brightness with the beat; `--screenfxcheck` measures flashes (whole
  picture and quarters, 3 a second at most), the unit tests the director's cuts.
- **Checks**: `tools/screenfxcheck.sh` (windowed, a minute; sheet in `test_output/2597/screens/`), `--screenfxshots` on the
  real tiles for the screens in the show (`ScreenFxShots`).
- A screen shows the camera only when the desk says so (`LightDesk`): side screens in groove, chorus and peak (a drop), the
  centre wall in calm.
- The automatic **Title** is left out while the camera on air films a stage screen (`ConcertCameras.ScreenInFrame`): a filmed
  screen shows the title already, and a second one over it read as a mistake. A held cue still shows it.
- Not screen effects, left out: stop motion sets and dioramas (built sets); a true datamosh needs motion vectors (`smear`
  imitates it).
