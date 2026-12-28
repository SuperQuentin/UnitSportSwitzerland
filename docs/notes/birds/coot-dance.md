# Coot dance (#3290)

- **Trigger (authority: dedicated server, or the game offline; `BirdLife.CheckDances`, 10 Hz)**: a player on
  foot within 45 m horizontally, looking within 35 degrees of a raft (3+ Eurasian Coots of one flock, `Swimming`,
  within 15 m of their middle) for 0.6 s. 40 s of dance, then 3 minutes' rest for that flock (also from the moment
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
- **Bolder while dancing**: flush at 5 m (16 m swimming). A flush or a kill of one dancer flushes the whole raft
  (`BreakDance`).
- **Wire** (protocol 132): the snapshot's state byte bit 0x40 says dancing; such a bird's position, yaw and
  velocity are the ring's centre, its base yaw and (start mod 1024 s, radius, index*256+count), sent every 2nd
  tick. Peers pose from `ClockSync.SimNow`, so all see one phase, a late arrival included.
- **Tune** (`CootTune`, original 8 s chip loop, in the sound player by itself): one positional player, at the
  nearest dancing raft within 60 m, started at the dance's age, faded out after.
- **Checks**: `--cootcheck[,dir] --world fixture --chunks fixture:lake` (offline; windowed with a folder saves
  pictures); `tools/cootnetcheck.sh` (server + two clients on the lake fixture, server flag `--cootraft dx,dz`:
  same dance on both, a client back mid-dance, a shot).
