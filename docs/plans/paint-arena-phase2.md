# Paint arena phase 2: networked 4v4 match, implementation design

**Marks.** [V] = read in code. [A] = assumed or estimated, not run. No builds, checks or measurements were run and nothing was changed.

**`WT`** below is the phase 1 branch `feat/2408-paint-arena-prototype`; line numbers are from Dec 16 2026.

**Status: approved to build after the phase 1 tuning** (camera, grip, dive area, climb jumps, sounds, charged shot).
Overview and owner decisions: `paint-arena.md`. Tracking issue: #2408. The defaults in section 10 are used unless the
owner says otherwise.

## 0. Findings that change the plan

1. **Drips dominate the traffic, not shots.**
   - `PaintShots.cs:158-165` drops a 0.35 m splat every 0.7 m of path, so a 12 m shot makes about 17 drips plus 1 impact [V].
   - At 6.25 shots/s that is about 110 splats/s per held trigger, or about 900/s with eight firing [derived]. The plan assumed about 8/s.
   - A splat therefore has to be 5 bytes and batched. That still fits (section 2).
2. **The arena will be turned relative to each player's world.**
   - Under `--frame earth` the origin's axes are carried along by least rotation (`Core/WorldOrigin.cs:105`, `OriginShifter.cs:317-320`). Two peers' worlds can differ in yaw by any amount.
   - `FootPlayer.Paint.cs` uses world directions as arena-local directions (lines 91, 220-223, 239-255) [V]. This must be fixed before networking.
3. **A player who disconnects mid-match would wake at the arena.** `ServerWorld.cs:922` calls `_sleepers.PeerLeft` before any game's `PeerLeft` (line 933), and it stores `body.NetGlobal` (`Sleepers.cs:171`) [V].
4. **`Teleporter` cannot put a body in the arena.** It settles on terrain. `FootPlayer.PhysicsStep` also does nothing until `_placed`, which waits for terrain collision (`FootPlayer.cs:4218-4230`) [V]. Entry needs its own path.
5. **Name tags would give away hidden swimmers.** Every remote body has a `NameTag` (`FootPlayer.cs:1726`) [V].
6. **The note `paint-play.md` says "server owns movement".** That contradicts your fixed decision. The fixed decision wins; correct the note.

## 1. Classes and files

### New, in `src/PaintArena/`

| File | Responsibility | Key signatures |
|---|---|---|
| `PaintWire.cs` (pure) | All packing | `static int Pack(in Splat, PaintKind, Span<byte>)` (5 B); `Splat Unpack(ReadOnlySpan<byte>)`; same for `FireMsg`, `ShotMsg`, `VitalsMsg`; `byte[] PackGrid(PaintGrid)`; `bool LoadGrid(PaintGrid, byte[])` |
| `PaintArc.cs` (pure) | One shot's flight, shared by client and server | `struct PaintArc { bool Step(ArenaLayout, List<PackedSplat> drips, out Impact) }`, fixed 1/60 s steps from launch |
| `PaintMatch.cs` (pure) | One server match: grid, vitals, arcs, scores, splat log | `Fire(idx, FireMsg, now)`, `Claim(idx, HitMsg, now)`, `Moved(idx, PaintPose, now)`, `Tick(dt, now)`, outbox lists |
| `PaintRules.cs` (pure) | Validation and constants | `bool FireOk(...)`, `bool ClaimOk(...)`, `MoveVerdict CheckMove(...)`, `Teams(...)` |
| `PaintHistory.cs` (pure) | 1 s ring of validated poses per player | `bool Within(point, from, to, slack)` |
| `PaintMatchState.cs` (pure) | Lobby and roster state, JSON as `VsState` | `PaintPhase {Lobby, Countdown, Playing, Reveal, Results, Closed}` |
| `PaintShownGrid.cs` (pure) | Confirmed grid plus pending predictions | `Predict(Splat, now)`, `Confirm(Splat)`, `Expire(now)`, `byte[] Cells` |
| `PaintManager.cs`, `.Round.cs`, `.Serve.cs`, `.Client.cs` | Node `World/Paint` on both sides | as `VersteckisManager`; `CreateServer`, `CreateClient`, `Command`, `Open`, `Join`, `Start`, `Leave`, `ServerTick`, `PeerLeft`, `SendTo`, `Together`, `Withheld`, `ReturnPlaceOf(peer)` |
| `PaintBodyView.cs` | Marmot, marker, tank, bump and ripples for **any** body | `Show(in PaintLook look, float dt)`, split out of `PaintPlay._Process` (327-443) |
| `IPaintSource.cs` | What a `PaintPlay` is attached to | `Fire`, `TeamOf`, `Vitals`, `CanControl`; offline and networked versions |
| `PaintNetProbe.cs` | `--paintnet a\|b\|c` | as `VersteckisNetProbe` |
| `Ui/ActivitiesScreen.Paint.cs`, `PaintScoreBar.cs`, `PaintRevealView.cs` | UI | section 7 |

### Changed

- **`PaintGrid.cs`**
  - Add `Load(cells)`, which restores `_scoring` and bumps `Version`.
  - Add `Cover(in Splat, List<int>)`, which lists cells without applying them.
  - Split the cell loop at 221-261 so `Apply` and `Cover` share it.
- **`PaintShots.cs`**: becomes the drawing of `PaintArc`s. Paint goes through the source, not `Arena.Paint`.
- **`PaintVitals.cs`**
  - Reused on the server as it is.
  - Add `TryFire(cost, slack)`.
  - Let the match, not `Tick`, decide a respawn when networked.
- **`PaintPlay.cs`**: `Team` settable (fixed to A at line 23). Dummies, reset and timer become offline only.
- **`FootPlayer.Paint.cs`**: arena-to-world turn for directions, replicated `PaintPose`, `PaintEnter(at, yaw)` that sets `_placed = true`.
- **`FootPlayer.cs`**
  - Add the replicated property beside `SchwingPose` (1517) and to `OnChangeProperties` (1540).
  - Return early from `RescueFromVoid` (4814) when `PaintMode` is set.
  - Remote bodies of a match are not solid (`FitRemoteBody`, 1815).
- **`ServerWorld.cs`**
  - Create after Versteckis (480-490).
  - Add to the `Together` chain (487) and combine `Withheld` (489).
  - `SendTo` (907), `PeerLeft` (933), sleeper override (922).
- **`ClientWorld.cs`**: client manager and probe, next to Versteckis at 1679-1692.
- **`Sleepers.cs`**: `PeerLeft(peer, body, name, GlobalPos? at = null)`.
- **Others**
  - `ChatManager.cs`: property and `/paint` dispatch beside `/vs` (1405).
  - `ChatCompleter.cs`, `ControlsHelp.cs`, `InputHints`.
  - `Net/Handshake.cs:156`: `Protocol` 105 to the next free number at merge.
  - `BrManager.cs:274` already refuses entrants of other modes [V].

### Reuse as is [V]

- `Core/Rounds.cs`, with a mode "paint", `NoTeleport` text and `ChatScope`
- `Inventory.BeginMatch/EndMatch` (`Items/Inventory.cs:814-849`)
- `InviteService.Register` (kind `paint`) and `Parties`
- `Ui/FollowCam.cs`
- `HitGuard.TryShot`'s token-bucket idea (`Combat/HitGuard.cs:45`)
- The Versteckis rate limit, reply pattern, idempotent release and opener hand-over

## 2. Messages

All are RPCs on `World/Paint`.
- **Channel 7** carries paint. Channels 2-6 are taken by assets, web radio, concert, cinema and traffic [V].
- **Channel 0** carries the lobby and phase messages, so they stay in order with `Enter` and `Release`.
- **Positions** are arena-local centimetres: x 13 bits, z 12, y 10. They need no frame, because every peer maps them through the match's anchor.

### Client to server

| Message | Mode | Fields | Rate, size |
|---|---|---|---|
| `Fire` | reliable, ch 7 | seq u16, muzzle 5 B, direction 2 x i16 (after spread), charge u8 (0 = marker) | up to 6.25/s, 12 B |
| `Claim` | reliable, ch 7 | shot seq u16, victim index u8, point 5 B, age of the arc u8 (1/60 s) | on a hit, 9 B |
| `Resync` | reliable, ch 7 | match id, last splat number | at most once per 2 s |
| `/paint open, join, start, leave, team` | through chat, as `/vs` | text | rare |

Body movement needs no new message: the existing 30 Hz state carries it. One new replicated **`PaintPose` int, on change**:
- team 2 bits, dive 1, in paint 1, climbing 1, wall direction 2
- trigger held 1, charging 1, alive 1, match slot 3

Do not put the aim pitch in it. It would change every tick, and on-change properties are sent reliably.

### Server to client

| Message | Who | Mode | Fields | Rate, size |
|---|---|---|---|---|
| `Games` | all peers | reliable, ch 0 | JSON roster and phases, as Versteckis | on change only |
| `Enter` | one entrant | reliable, ch 0 | match id, layout id, anchor ECEF (3 doubles), team, spawn, `PlayingAt` | once |
| `Splats` | entrants | reliable ordered, ch 7 | match id u8, first number u32, N x 5 B | 20 Hz |
| `Shots` | entrants but the shooter | unreliable, ch 7 | shooter, muzzle, direction, charge: 11 B each | 20 Hz batch |
| `Vitals` | own player only | unreliable ordered, ch 7 | last accepted shot seq, health u8, tank u8, protected u8 | 10 Hz, 6 B |
| `Down`, `Up` | entrants | reliable, ch 7 | victim, attacker, spawn, time | event |
| `HitTold` | shooter and victim | reliable, ch 7 | victim, damage, shot seq | event |
| `Check` | entrants | reliable, ch 7 | splat number, FNV-1a checksum | every 2 s |
| `Snapshot` | asker or late joiner | reliable, ch 7 | splat number, grid at 2 bits a cell, deflated | on demand; 20 KB before deflate, 2-6 KB after [A] |
| `Final` | entrants | reliable, ch 0 | cells per team, per-player stats | once |

**Splat (40 bits).**
- x 13, y 10, z 12 bits; kind 3 bits (drip, impact, burst, four charge sizes); team 1 bit; 1 spare.
- The radius comes from the kind.
- **The seed is a hash of those bits.** It costs nothing on the wire, and a correct prediction produces exactly the confirmed cells.

**Bandwidth [A].** The worst case of 900 splats/s is about 4.5 KB/s, plus shots at about 0.6 KB/s: about 5-6 KB/s to each client. The existing player relay comes on top.

**Ordering.** `Check` and `Snapshot` share the reliable ordered channel with `Splats`, so a checksum always refers to an exact grid.

**Interest.**
- Paint messages go to the match's entrants by a peer list, never by distance.
- Bodies: `Together` returns true inside a match, which gives the 30 Hz relay (`InterestService.cs:303`) [V].
- `Withheld(viewer, target)` is true when exactly one of them is in a running match, or they are in different matches. It wins over everything, including the rule that shows nearby players [V].

## 3. Server validation

The server holds `ArenaLayout`, `PaintGrid`, vitals and arcs, and no scene node. It turns `NetGlobal` into arena-local doubles with `FrameAxes.Enu(anchor).FromEcef`.

| What | Rule | Tolerance | On failure |
|---|---|---|---|
| Phase, alive | Playing, in this match, alive | none | dropped |
| Fire rate | token bucket at 0.16 s | 3 shots deep, refill / 0.85 (`HitGuard` values) | dropped |
| Charge | charge x 0.9 s <= time since the last accepted shot | + 0.15 s; otherwise clamped to what fits | clamped |
| Damage, cost | server's own: 35 + 35 x charge, 12 tank; marker from `PaintTuning` | none | n/a |
| Tank | server vitals must cover the cost | 3 units, then set to 0 | dropped; next `Vitals` corrects the client |
| Muzzle | within 1.3 m of the shooter's chest in the last 0.4 s of history, and a clear `Raycast` from chest to muzzle | + speed x 0.1 s | dropped |
| Not diving | `PaintPose` dive bit clear within the last 0.25 s | 0.25 s | dropped |
| Hit: the shot | the seq was accepted, not used for a hit before, age <= 1.6 s | n/a | refused |
| Hit: the path | the point lies on the **server's own arc**, before its first wall | 0.6 m | refused |
| Hit: the victim | the capsule was there between now - 0.6 s and now | 0.6 m + victim speed x 0.05 s, at most 1.0 m | refused |
| Hit: hidden | refused only if the victim's dive was valid for the whole 0.6 s window | n/a | refused |
| Dive hidden, fast refill | dive bit, **and** own paint on the server grid under or beside the body, with the same minimum area as the client's rule | 0.3 s after paint is lost; use the client's *leave* threshold | treated as an exposed marmot, slow refill |
| Enemy paint damage | from the server's grid and position | 0.2 s before it starts | n/a |
| Speed | path over 1 s <= 9 m/s x 1.25 + 1.5 m; upward <= 7.5 m/s x 1.25 | 3 strikes in 2 s | put back at the last good place |
| Through walls | the segment between two states less than 0.1 s apart, at body-centre height, must not cross a box | 3 strikes in 2 s | put back |
| Climbing | climb bit set: own paint on a wall within 0.8 m | 0.3 s | falls under the upward-speed rule |
| Bounds | inside `Bounds` + 1.5 m, y > -4 | n/a | respawn, as offline |

Movement checks pause for 1 s after an `Enter` or an `Up`, until the body is near its spawn.

**What a forged client can still do**
- Aim perfectly, and fire at full rate with no spread.
- See hidden swimmers, because their positions are sent.
- Move about 25 % too fast.
- Claim hits up to 0.6 s in the past.
- Refuse to report that it was hit? No: the victim is never asked.

**What it cannot do:** paint without shooting, shoot through walls, exceed the tank, teleport, or set any score.

Also refuse the normal `RelayHit` item hits when either side is in a paint match. Its only gate I found is `PvpRules.Allows` (`Items/ItemEvents.cs:255-258`) [V]. One line covers it.

## 4. Prediction, reconciliation and what others see

**Own splats.**
- `PaintShownGrid` keeps the confirmed grid (numbered splats only, the one that is checksummed) and a small pending map from cell to team with an expiry.
- The shooter's client runs the same `PaintArc` and predicts at once.
- A confirmed splat clears its cells from the pending map. An unconfirmed one expires after max(0.6 s, 2 x RTT + 0.3 s), and the cell shows the confirmed colour again.
- The texture, dive, climb and ground reads all use the shown grid.

**Tank.** Predicted locally. On `Vitals`: server tank minus the cost of shots not yet acknowledged. Ignore differences under 3; ease larger ones over 0.3 s; snap if the server says empty.

**Health and being splatted.** Never predicted. The shooter sees the hit marker only on `HitTold` (one RTT). Regeneration is run locally between updates.

**Dive, climb, jump.** Entirely local, as now. If the server disagrees about the paint, the player is simply not protected. The body is never pulled out of a dive.

**Respawn.** The server sends `Up` with a place. The client moves there 1 s before the figure is shown again. Remote copies then finish gliding while hidden. This matters because the interpolator only snaps beyond 25 m, and the arena is 48 m long.

**A remote peer shows:**

| State | Shown |
|---|---|
| Standing | normal figure, marker and tank in team colour |
| Diving in paint, slow | nothing at all: no figure, name tag, footsteps or shadow |
| Diving in paint, above 3 m/s | bump and ripples in the team's colour |
| Diving off paint | the marmot |
| Climbing | bump on the wall, using the 2-bit wall direction |
| Shooting | arcs from `Shots`, drawn only: they paint nothing and hit nothing locally |
| Splatted | burst of drops, then hidden until `Up` |

- Enemy name tags are hidden throughout a match; teammates keep theirs. Check `ChatBubbles`, the party markers and `FarMarkers` for the same leak [A].
- The pose arrives up to 0.1 s late, because the relays check on-change properties at 10 Hz [V]. That is inside the interpolation delay.
- Remote bodies are not solid in a match. Otherwise a hidden swimmer can be found by walking into it.
- `PaintPlay`'s ripple colours are hard-coded orange (lines 122 and 431) [V]: take them from the team.

## 5. Where the arena lives

**Recommendation: in the sky, not in the interiors' pocket.**
- A fixed site per server: the default spawn's latitude and longitude, at altitude 6,000 m.
- Match slot k is 400 m further east. Up to 8 slots.

| | Sky at 6,000 m | Below -2,000 m |
|---|---|---|
| Void rescue | passes: only below-ground bodies are moved (`FootPlayer.cs:4838`) [V] | would be pulled up, unless marked as an interior |
| Interest | true position [V] | moved to the surface (`InterestService.cs:333`) [V] |
| Light and sky | normal daylight and horizon | indoor environment (`DayNight.cs:143,160`) [V] |
| Ground query | normal | `GroundQuery.cs:70` returns the point itself [V] |
| Space regime | starts at 60 km, not reached [V] | n/a |

The highest ground is about 4,600 m, so nothing reaches the arena.

**Entering**
1. `OriginShifter.ShiftTo(anchor E, N)`. This keeps coordinates small and "up" exact at the arena.
2. Create the `ArenaNode` with transform `origin.SinceAnchor(anchorEcef)`. Origin shifts then move it like any node.
3. `PaintEnter` places the body with `_placed = true`, behind the existing phone or fade curtain. There is no wait for terrain.

**Leaving**
- `Teleporter.TeleportTo(GlobalPos)`, with a full position saved at entry (Versteckis keeps only E and N, `VersteckisManager.Client.cs:162`) [V].
- It settles on terrain, so someone who entered from inside a building returns outside it.

**Other systems**

| System | Behaviour |
|---|---|
| Streaming | terrain under the site loads as for any body; all slots share a few tiles |
| Precipitation | suppress while `PaintMode` is set [A: `OccasionPrecip` not read fully] |
| Hunger, wanted level | neither exists in `src` (searched) [V] |
| Stamina, free climbing, adventure | already off under `Permissions.InMatch` or `Rounds.InRound` [V] |
| Vehicles | must be on foot; at Countdown a rider gets off and the vehicle stays parked |
| `/tp`, `/goto`, `/city` | refused by `Rounds.PlayingIn` (`ChatManager.cs:1261, 1747, 1888`) [V] |
| `/fly`, spectator, admin speed | off in a match (`ClientWorld.cs:2310-2312`, `FootPlayer.MoveSpeed.cs:31`) [V] |
| Chat | `Rounds` chat scope; check how line 998 depends on Versteckis (it tests `Versteckis != null`) |
| Live map and map screen | show the player at the **return place**, not at the site [needs one hook in `LiveMapPlayers`] |
| Bystanders | see neither bodies (`Withheld`) nor arena (only entrants have the node), and cannot collide with it |

**Several matches** are separated three ways: 400 m apart, mutual `Withheld`, and messages by entrant list.

## 6. State machine

`Lobby (90 s) -> Countdown 5 s -> Playing 180 s -> Reveal 8 s -> Results 20 s -> Lobby again (rematch) or Closed`

- Times are absolute `ClockSync.SimNow` stamps sent in the state, as in Versteckis.
- Entry happens at Countdown. Shots count from `PlayingAt`.
- `--paintmin n` (default 2) is the least number of players. Start is the opener's, or automatic at 8 or at the end of the lobby.
- **Teams:** parties stay together if sizes allow, then the smaller team is filled. Uneven teams (2v1) are allowed; no bonus in phase 2.

| Event | What happens |
|---|---|
| Leave in Lobby | removed; the opener role goes to the next player; empty lobby closes |
| Leave in a running match | confirm, then `ReleasePeer` (idempotent); their paint stays |
| One team becomes empty | the match goes straight to Reveal; the other team wins |
| Disconnect or client crash | `OnPeerDisconnected` asks `ReturnPlaceOf(peer)` **before** `_sleepers.PeerLeft` and passes it on. The sleeper lies at the return place, and the player wakes there. The pack is safe, because nothing is saved between `BeginMatch` and `EndMatch` [V] |
| Link lost, peer silent | ENet's timeout, then as above; the body stands exposed until then |
| Rejoin within the match | phase 2: joins as a new player and wakes at the return place; no seat is held |
| Late join | allowed in Playing until 60 s are left, to the smaller team: `Enter`, then `Snapshot`, then `Splats` from that number |
| Join during Countdown | allowed if there is a seat |
| Host leaves (hosted server) | the server process ends with its parent; every client loses the link: local clean-up in `ClientExit`, then as a server crash |
| Server stops cleanly | `_ExitTree` closes the matches and releases everyone, as `VersteckisManager` line 113 |
| Server crashes or restarts | matches are lost. At Countdown the server writes each proven player's return place to `user://paint_returns.json` through `JsonStore.SaveAsync` and removes it at release. At boot, leftover entries become sleepers |
| Lost `Release` | not possible on a live link (reliable). On any link loss the client runs the same release locally, without the teleport |
| `/speed` change | timers follow `SimNow`; arcs use simulated time |

The release order is fixed: mark left, stop `FollowCam`, clear `PaintMode`, `EndMatch`, `SetInMatch(false)`, teleport back, free the arena after arrival.

## 7. Lobby, HUD, reveal and results

**Entry**
- A tab "Paint arena" in Activities, copied from `ActivitiesScreen.Versteckis.cs`: games with Join, an open form, roster, Start, Leave. Every button runs a `/paint` command.
- `/paint open | join [id] | start | leave | team a|b`
- Invites go to the party and to players within 1.5 km, through a `paint` invite kind.

**In the match**
- Top centre: the clock, with four figures per side that grey out while splatted.
- Plan section 3 keeps the score hidden until the reveal. So the score bar shows no percentages; remove the prototype's readout (`PaintHud.cs:107`) outside the sandbox.
- A lead hint at 60 s left is optional.
- Teams differ by more than colour: a shape on the tank and in the score bar. Offer a second colour pair for colour-blind players.

**Reveal (8 s).** Camera above the arena, paint frozen on the `Final` snapshot, a bar that fills from both sides, then the winner. In VR the view is not moved: a panel in front shows the same bar and a still picture from above.

**Results (20 s).** A table with ground painted, splats and times down, then "Again" and "Leave".

| Action | Keyboard | Pad | VR |
|---|---|---|---|
| Shoot | left mouse | right trigger | right trigger |
| Charged shot | right mouse, hold and release | left shoulder (`AimItem`'s binding, `PlayerInput.cs:816`) [V] | B button, hold and release |
| Dive | Ctrl | left trigger or B | left trigger |
| Jump | Space | A | A |
| Score and roster | Tab | Back | wrist panel |

- On foot in VR the triggers act as the pad's shoulders (`XR/XrPad.cs:16-17`) [V], so `ReadKeys` (`PaintPlay.cs:158`) does not get a left or right trigger axis there. It needs its own VR branch.
- Dive in VR lowers the camera. Use a short fade instead of the eased drop, and no camera pull-back on walls.
- Add rows to `ControlsHelp`, `xr/vr-action-map` and `bots/bot-capability-map`. Keep `Controls` as the bots' entry for phase 3.

## 8. Tests

**Unit (tier 0, linked in the tests csproj beside line 251 [V])**
- `PaintWire`: round trip of every message; bounds and clamping; malformed input.
- Grid: `Pack` then `Load` gives the same checksum and counters; `Cover` equals the cells `Apply` changes.
- `PaintArc`: two instances give identical splats; results do not depend on frame size.
- `PaintShownGrid`: predict then confirm; predict then expire; an enemy splat over a pending cell; confirmed checksum untouched by predictions.
- `PaintRules`: each row of section 3, one pass and one fail.
- `PaintMatch`: every phase change and every row of section 6; team balance with parties.
- A turned frame (37 degrees): grab, climb and shot results equal the unturned ones.

**`tools/paintcheck.sh`**, through `lib/twoclient.sh`, free port, `--paintmin 2`. Run it with `TEST_FRAME=flat` and `earth`.
1. A opens, B accepts the invite, both enter. B's arena pose matches A's copy of B within 0.3 m.
2. A shoots a wall: the same number and checksum on A, B and the server.
3. A dives in its paint: on B no figure and no name tag; then the bump while swimming; then the climb on a wall.
4. A hits B until B is down: health, burst, respawn and protection on both.
5. Forged by the probe, each must be refused and logged: 30 shots/s; full charge after 0.1 s; a hit through a wall; a hit on a far victim; a claim for an unknown shot; a dive with no paint; a 15 m jump.
6. One cell is changed in B's confirmed grid: `Check` finds it, `Snapshot` repairs it within 5 s.
7. C joins late and has the same checksum.
8. A third client on the ground never gets A or B.
9. B's process is killed and B rejoins: it is at its start place, with its pack and cash.
10. Two matches at once: no splat crosses over.
11. The end: equal percentages everywhere; both back at their start place.

**Lag.** I found no lag option in the tools or the net code [V by search]. Add `--paintlag ms[,jitter]` to `PaintManager`: it queues the manager's own sends and receipts, debug builds only. It does not delay body states; a real network delay test stays manual. Run 2-6 at 0 and at 150 +/- 40 ms.

Add `checkmap.txt` lines: `src/PaintArena/` and `src/Player/FootPlayer.Paint` net `tools/paintcheck.sh`.

## 9. Steps, about one commit each

| # | Step | Verified by | Needs |
|---|---|---|---|
| 1 | Turned-arena fix in `FootPlayer.Paint`, `PaintPlay`; `PaintEnter`; rescue skip | `--paintcheck` with a 37 degree arena | prototype landed |
| 2 | `PaintGrid` `Load`, `Cover` | unit | - |
| 3 | `PaintWire` | unit | - |
| 4 | `PaintArc`; `PaintShots` uses it; seed from the bits | unit, `--paintcheck` | 3 |
| 5 | `PaintRules`, `PaintHistory` | unit | 3 |
| 6 | `PaintMatchState`, `PaintMatch` | unit | 2, 4, 5 |
| 7 | `PaintShownGrid` | unit | 2 |
| 8 | Split `PaintBodyView` and `IPaintSource` out of `PaintPlay` | `--paintcheck`, pictures unchanged | 1, 4 |
| 9 | `PaintManager` lobby, commands, invites, `Rounds`, protocol bump | script scenario 1 without the arena | 6 |
| 10 | Enter, leave, site, `Withheld`, sleepers, return file | scenarios 1, 8, 9, 11 | 1, 9 |
| 11 | Fire, splats, checksums, snapshot, `--paintlag` | scenarios 2, 6, 7, 10 | 7, 10 |
| 12 | Vitals, hits, down and up, movement checks | scenarios 4, 5 | 11 |
| 13 | `PaintPose` and the remote view | scenario 3 | 8, 10 |
| 14 | Activities tab | UI check, pictures | 9 |
| 15 | Score bar, reveal, results | pictures on desktop and VR preview | 11 |
| 16 | VR input, control rows, notes, checkmap, cost measurement | full script in both frames | all |

**In parallel without shared files**
- 2, 3 and 1
- then 4, 5 and 7
- then 6 and 8
- later 14 with 11, and 15 with 13

Steps 9-12 all touch `PaintManager*` and the `ServerWorld` hooks: one person, in order.

## 10. Risks and decisions

**Risks**
1. **Server cost.** 900 splats/s at 12-60 microseconds (the prototype's figures for larger splats) is 1-5 % of a core per match [A]. Measure in step 11. If it is too much, raise `DripSpacing` to 1.0 m.
2. **Head-of-line stalls.** One lost packet delays all paint for about one RTT. Prediction hides it for the shooter.
3. **Float differences** between x64 and ARM can move a predicted splat by a cell. This is cosmetic: only the server's splats count.
4. **A splat paints the floor behind a thin wall** (known gap in the notes). It now affects the score. Fix it in `Apply` before the protocol is fixed.
5. **The moving prototype.** Steps 1, 4 and 8 touch the files the other agent is editing.

**Decisions for the owner**

| Question | My default |
|---|---|
| Arena in the open sky, or a closed pocket? | sky at 6,000 m |
| Score hidden until the reveal, or live percentages? | hidden, as in the plan |
| Late join? | yes, until 60 s are left |
| Can a dropped player take their seat back? | not in phase 2 |
| Rewards? | none in phase 2; add with bots, when results are harder to farm |

## Not verified

- How rain, sound and far markers behave at 6,000 m
- The VR button mapping on a headset
- `ChatManager.cs:998` with two modes that scope chat
- Every figure marked [A]
