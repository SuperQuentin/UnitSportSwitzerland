# Paint arena: the fight (#2408 phase 2, steps 11 and 12)

The server owns the paint, the health, the tank and the respawn; a client only predicts its own shots. Code: `PaintManager.Net.cs` (channel 7, RPCs, `--paintlag`),
`PaintManager.Judge.cs` (server: fire, claim, resync, traffic, refusals, cost), `PaintManager.Fight.cs` (client), pure parts in `PaintNetState.cs`
(`PaintClientSync`, `PaintMsgBucket`, `PaintRefusals`, `PaintLag`), the server match in `PaintMatch.cs`.

- **Fire.** The client solves the launch (`SolveLaunch`, spread), quantises it into a `FireMsg` and launches its own arc from that message into `PaintShownGrid.Predict`.
  The server accepts any unit direction (it cannot know the aim) but checks the muzzle against the chest history (1.3 m plus speed slack, no wall between), the rate
  (0.16 s) and clamps the charge to what the time since the last shot allows (a `note:ChargeClamped`). Splat seeds are a hash of the bits, so a prediction equals the confirmed splat.
- **Splats.** The server numbers every splat in `PaintMatch.Log`, sends batches at 20 Hz; `PaintClientSync.OnSplats` applies them in order, drops another match's (`Foreign`),
  and asks for a snapshot on a gap. A `Check` (number + checksum) every 2 s finds a wrong cell; a snapshot repairs it (about 2.5 s with 80 ms of lag, limit 5 s).
  A late joiner gets the snapshot, then the batches since.
- **Hits.** The shooter's own arc tests enemy capsules (`EnemyAt`: not protected, not dead, not diving in paint) and sends a `ClaimMsg`; the server checks the shot id,
  the arc point (`PaintArc.PointAfter`), range, walls and `PaintHistory` of the victim. 26-34 damage a marker hit: down in 3-4. Down and Up go to the whole game, `HitTold` to the two
  involved. Health and protection are never predicted; the tank is (server tank minus the unacked shots; a difference under 3 is ignored, else it snaps).
- **Moves.** The pose rides the replicated `FootPlayer.PaintPoseBits`; `PaintMatch.Moved` checks speed, jump and walls (`CheckMove`), a dive with no paint under it is a
  `note:DiveNoPaint`, three strikes put the body back (`PutBack` RPC, `PaintManager.PutBacks` counts them); a position out of the arena is put back at once.
  Checks rest `MovePause` after a put-back.
- **Refusals** are logged once as `[paint] refused: peer N <what>` and then counted in a `refused again within 5 s` line; each peer has a 30/s message bucket (`flood`).
- **Commands.** `/tp`, `/goto` (server `RefusedInMatch`), `/city`, the fly camera and creative mode are refused in a match; item hits (`RelayHit`) do nothing inside a match.
- **Lag.** `--paintlag ms[,jitter]` delays each channel-7 send and receipt of that process (in order), about 2 x ms of round trip.
- **Cost** (`[paint] match N: server cost ...` in the server log on release): two matches, 8 players, full fire: 0.11 to 0.15 % of a core, worst frame 8 to 18 ms
  (the first frames of a match), about 390 B/s a client while firing.
- **Checks.** `tools/paintcheck.sh` phase `fight` (probe roles P U X I J in `PaintNetProbe.Fight.cs`; `LAG=40,15` for the lag; `PICS=1` for the pictures in `test_output/paint_fight/`);
  unit tests in `PaintNetStateTests`. Protocol 108 is a placeholder number: re-check it when merging.
- **Bots.** Every action is on `PaintIntent`; a bot needs the server path `PaintMatch.Fire/Claim/Moved` driven from the server (row in `bots/bot-capability-map`).

## Shooting from the dive, judged on the dive edge (#2408)

Rule `PaintShootDive` (client, in `PaintPlay.Begin`, so a bot gets it through the intent too): fire with the dive key held pops out of the paint, shoots, and goes back under.
- **The server cannot judge a shot against "the pose now"**: the pose rides `PaintPoseBits` at 30 Hz on another channel than the fire message and can land ~0.1 s after the pop, while
  `PopUpReady` is 0.1 s. A loose time window either refuses a legitimate first shot or lets a hidden one through.
- **Dive-edge counter** (`PaintPose.Edge`, 4 bits, mod 16, bits 19..22 of the pose): `FootPlayer.PaintEdge` is incremented on every dive flip, and each `FireMsg` carries the edge it
  was fired from (`FireMsg.Edge`, size 13). `PaintRules.ShotEdge` gives Ok (that edge's pose says up), Diving (it says down, or the edge is stale/forged) or Hold (the edge is 1..3 ahead of
  the last pose seen: the pose has not arrived). A held shot waits at most `ShotHoldMax` (0.4 s), at most 4 per player (claims for a held shot wait too), and is replayed by
  `PaintMatch.Tick` when the pose lands; held out it is refused as `fire:Diving`. A shot from the edge BEFORE the successor's pose by up to `EdgeGrace` (0.5 s) is still Ok (the player dived back
  under after shooting; the older edge was up).
- **Remote peers**: a shooter is drawn up for `PaintRemote.ShotShowSeconds` after each shot it is told of (`Other.ShotAt`), so no shot comes out of nothing; pop and dive sounds are played
  by the owner's own body only (`PaintPlay.BodySounds`), so there is no sound spam.
- **Check**: `tools/paintcheck.sh` phase `fight`: P dives in its own paint, shoots with the dive held, hides again; U sees the figure by the frame of the first shot, no flicker, shots drawn ==
  shots sent; the server logs no `fire:Diving` for it; two forged shots (the wrong edge, edge+1 over a pose that says diving) ARE refused. Also with `LAG=40,15`.
- **Bots**: the server-run body passes its own `PaintEdge` to `PaintMatch.Fire`; the rule is on the intent, so nothing else is needed.
- **`note:ChargeClamped` check**: the forged full charge follows a plain shot that the server acked (`PaintManager.LastAckedSeq`), never one the rate limit refused, else no `LastShotAt` exists to clamp against.
