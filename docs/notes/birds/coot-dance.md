# Coot dance (#3290)

- **Trigger (authority: dedicated server, or the game offline; `BirdLife.CheckDances`, 10 Hz)**: a player on
  foot within 45 m horizontally, looking within 35 degrees of a raft (3+ Eurasian Coots of one flock, `Swimming`,
  within 15 m of their middle) for 0.6 s. 48 s of dance, then 3 minutes' rest for that flock (also from the moment
  one is broken off). The numbers and rules are in `CootDance` (plain C#, `CootDanceTests`).
- **Look**: offline the camera's direction. Online `FootPlayer.NetLook` (the camera's heading in 64ths, on
  change): in third person the body keeps its heading while the view turns, so `NetYaw` would not do.
  Server-run bots are `Npc` bodies and are no bird observers: they neither start a dance nor scare a raft.
- **The ring**: radius by count (`RingRadius`, about 0.8 m a coot), dancers in the order they already lie. If any
  of 8 points round it is not water (`IsWater`: water level over the bed, or the cover) it shrinks twice, then
  they dance in place (radius 0).
- **Choreography** (`CootDance.Pose(age, index, count, radius)`, 120 bpm): swim in 5 s, head-low rocking, pivots,
  wings arched and beating in turns, a chase round the ring, a finale with raised wings and hops, then turned
  outward to swim on. Only the body and wing nodes move (`Bird.Dance`/`Pose`): no mesh rebuild, no allocation.
- **The solo** (29-37 s, one loop of the tune): one dancer glides to the middle and does four figures of three
  beats each (side-to-side shuffle with looks, double pirouette wings high, a reared-up run on the water, a held
  bow), then back for the chase; the others stay on the ring, wings folded, bobbing. Who: `CootDance.Soloist`
  hashes the start exactly as the snapshot carries it (the same float bits everywhere) with the count, so no extra
  wire. The ring is turned at the start so that a gap faces whoever looked: the soloist dances to them.
- **Swimmers' waterline** (every swimming bird, `Bird.SwimY`): origin = water - `SwimDepth`; drawn birds ride the
  waves (`WaterField.TryLevelAt`), a headless server's stay on the still level. The old `+ 0.12` dated from before
  the water layer (water was paint on the terrain) and lifted every swimmer clear of it.
- **No geometry just under the surface**: the water draws shore foam over anything a few centimetres below it,
  which read as a white belly. A swimmer not lifted by a hop wears `Parts.Afloat` (everything under the water line
  folded up to just over it, legs included), and a dancer's lowest point is kept just over
  the water line whatever its tilt (`Parts.Hull`), so it neither sinks nor hovers: only a hop lifts it, and every
  hop lands. `--cootcheck` measures the drawn underside against the water (`Bird.Underside`).
  Swimmers cast no shadow (it fell on the lake bed and made them hover); the reared soloist splashes where it touches.
- **The zoom** (`SoloZoom`, pure, `SoloZoomTests`; fed by `BirdLife.Zoom`): each client's own, nothing on the wire.
  On foot, within 45 m, the soloist within 25 degrees of the view's middle (across and up: a normal look at a raft
  6 to 44 m off puts it 20 down to 15 up, first and third person, `--cootcheck`) and 3 s of solo left:
  `FootPlayer.SceneZoom` eases the field of view to 0.31 (68 to 21 degrees, 3.6 times the size) over 2 s and back
  over 1.3 s. That frame is narrower than the gate, so the drawn view also turns to the ring's middle on the same
  curve (`SoloZoom.Turn`, `BirdLife.DrawTurn`): `RenderingServer.CameraSetTransform` at `FramePreDraw`, never the
  camera node, so `LookYaw`, `LookPitch`, `NetLook` and whatever reads the camera keep the player's own view (screen
  labels placed by `UnprojectPosition` lag by that turn meanwhile). The turn is worked out from the view being
  drawn: a hand on a mouse is never still. The first-person held item is culled for the zoom.
- **What ends it**: a turn of 8 degrees from where the look was when it began, the soloist leaving the gate (6 degrees
  wider once started), walking, jumping, an item used, mounting, a menu or the mouse let go (another window), a key or
  button, a hit. It may start again in the same solo after 1 s of calm with 3 s left. Never small look movement,
  Shift, Alt, Ctrl, Meta, a key's release or Alt's free cursor (`CursorToggle`). A first version ended it for good on
  any look change of 0.06 degrees: one mouse count, so no player ever saw it, while every probe (no mouse) passed.
  `--cootcheck` therefore feeds real mouse motion through `Input` with the pointer captured, all solo long.
- **Log**: `[birds] solo zoom starts` / `ends: <reason>` / `no zoom this solo: <reason>`, once each.
- **Never** with a `FovOverride`, gun or throw aim, a range posture, riding, another camera (photo, movie,
  spectator), in VR, or with the setting off (Gameplay, "Zoom on scenes").
- **Bolder while dancing**: flush at 5 m (16 m swimming). A flush or a kill of one dancer flushes the whole raft
  (`BreakDance`).
- **Wire** (protocol 146): the snapshot's state byte bit 0x40 says dancing; such a bird's position, yaw and
  velocity are the ring's centre, its base yaw and (start mod 1024 s, radius, index*256+count), sent every 2nd
  tick. Peers pose from `ClockSync.SimNow`, so all see one phase, a late arrival included.
- **Tune** (`CootTune`, original 8 s chip loop, in the sound player by itself): one positional player, at the
  nearest dancing raft within 60 m, started at the dance's age, faded out after.
- **Checks**: `--cootcheck[,dir] --world fixture --chunks fixture:lake` (offline; windowed with a folder saves
  pictures close-ups of the solo and the player's view before and at full zoom; add `--clip-hq` and the engine flag `--fixed-fps 30` for GIFs in `test_output/clips/`: `coot-solo.gif` and the player's view zooming, `coot-zoom.gif`); `WINDOWED=1 ZOOM=1 tools/cootnetcheck.sh` (one client on a real server, the zoom with the mouse never still,
  `test_output/birdnet_cootzoom.png`); `tools/cootnetcheck.sh` (server + two clients on the lake fixture, server flag `--cootraft dx,dz`:
  same dance on both, a client back mid-dance, a shot).
