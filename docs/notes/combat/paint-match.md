# Paint arena: the others' bodies and the match's end (#2408, phase 2 steps 13 and 15)

**Others.** `PaintManager.Others.cs` keeps one `PaintBodyView` per remote seat (`Remote = true`: no squash picture on a dive in paint), fed each frame from the body's
replicated `PaintPoseBits` (the pose in 13 bits, the view's pitch in 6 more: `PaintPose.WithAim`, `PaintRemote.EncodeAim`). `PaintRemote.Of` (pure, `PaintMatchView.cs`) decides what
is shown: standing = figure, marker, tank and the team's badge; diving off paint = the marmot; swimming in paint = **nothing**, unless faster than `BumpSpeed` (then the
bump and ripples in the team colour); splatted = nothing. What a swimmer hides is switched on the body (`FootPlayer.PaintConcealed`, `PaintTagHidden`, `PaintSilent`), read by
`NameTag`, `BodySteps` (also `Played`, for a check), `ChatBubbles` and `AdventureCompass.PeerAt` (null inside a match). `FarMarkers` is server-side and skips a body in interest
(everyone of the match) and a withheld one. Enemy tags are never shown, a teammate's while its body is.

**Their dress (#2408).** The view dresses the marmot with `PaintMeshes.Dress` (scarf, goggles, pack) in the pose's team and shows the open cage tank; `PaintBodyView.SetTeam` swaps the two meshes and the materials, so a late or changed team leaves nothing behind. The remote paint level is **not replicated**: a remote tank and pack always show full. The back badge is a plate under the tank's foot, clear of the level. `PaintBodyView.Sample` puts one of everything in the prewarm view. Check: `Colours` in the `match` phase (each team, marmot and standing, on a remote peer).

**Server's word.** A pose may lie ("hidden in paint" over bare floor). `PaintMatch.ExposedMask` flags a seat whose Dive+InPaint pose the server's grid does not back for 0.4 s
(`PaintRules.ExposedAfter`); it goes as event tag 4 on change and with each check. The client then draws a marmot and `EnemyAt` no longer skips it, so a forged bit buys nothing.

**Down and up.** The Down event bursts in the attacker's colour at the body; the seat stays hidden until the Up event and then until `PaintRemote.Settled` (the copy has reached its
spawn, at least 0.35 s, at most 1.2 s): no glide from the place it fell. Protection (`_protectUntil`) shows as a pulsing shell (`paint_shield.gdshader`).

**Team kit.** In a match `FootPlayer.PaintKit` tints the jersey, shorts and helmet orange (A) or blue (B) and rebuilds once (`_visualKit`), undone on leaving; a triangle (A) or disc (B)
badge on a white plate is on the chest and over the tank (`PaintMeshes.BadgeA/BadgeB`, in the model viewer); a remote body only, the player's own back would fill its own third-person view.

**HUD.** `PaintHud.UseMatch`: a clock top-centre with four seats a side (own team left, grey while splatted), the countdown figure and "Go!", the last ten seconds red with a tick,
"X splatted Y" under the clock, the controls strip (no reset or timer) for the countdown and ten seconds. No score in a match. The splat edge is the colour of the hitting team.
Free-roam HUD (hotbar, cash, held name, inventory/map/quick-menu hints) is hidden while `PaintManager.InArena`. Cues play `PaintSounds.Beep/Go/Tick/Fill/Win/Draw`.

**Look.** The cameras in a match (the player's and the reveal's) use `ArenaNode.Sky()`: a plain light-blue background and an even ambient, since the valley's sky is near black at 6000 m. A match's arena uses `ArenaNode.Create(layout, inWorld: true)`: the same shader with `IN_WORLD`, which ignores the valley's sun, ambient and sky and lights itself as the
sandbox does (a fixed sun in the arena's frame, ambient 0.6).

**Reveal and results.** At the Reveal the server flushes the last splats and a checksum at once; `PaintMatchScreen` (made and ended from `Mine.Phase` alone, so a leave, a lobby that
returns or a dropped link end it) puts a camera above the arena, fills the bar from both ends to each team's share, names the winner (draw and forfeit handled), then shows
the results table and Again / Leave (Again has the focus; "Again" stays for the lobby the server returns the players to; Leave is `/paint leave`). It gives back the camera, the
pointer and the HUD in `Close`. Stats per player come from `PaintLobbies.Stats` into the state JSON.

**Invites.** A peer in a paint game has its paint invites dismissed (`InviteService.DismissAll`, a 1 Hz sweep and after a command); none is sent to one.

Check: `tools/paintcheck.sh` phase `match` (roles Y, Z, D; `PICS=1` for `test_output/paint_match/*.png`); pure tests `PaintMatchViewTests`.

**No free-roam in a match (step 16 follow-up).** `FootPlayer.TryInteract`, `FighterInteraction` and `CanEmote` do nothing while `PaintMode` is set; the E handler in `ClientWorld` returns in the arena; the server refuses `/fight`, `/aura`, `/schwing` (`Rounds.Playing`, "Not during a match") and `InviteService.Playing` refuses an invite to or from a player. Probe: `PaintNetProbe.Fight` `Refusals`.

**Sleepers.** A player in a match is away from the sleepers: `SleeperBook.Away` (server, `PaintManager.UseSleepers`) never sends or shows one to it, the client's `Sleepers.Hidden` hides the drawn ones while in the arena (the flat frame has no height separation: a body at the spawn's ground E/N is inside an arena that stands 6000 m up), and `Release` sends the list again. Check: `Killed()` and `InSky` in `PaintNetProbe.Arena`.

**VR input (step 16).** `PaintVrKeys.Read` (pure, `PaintRulesTests`): right trigger fires, left trigger dives (`XrPad.LeftPull/RightPull`, raw), A jumps, B held charges and let go fires; `PaintAimRay` leaves from `XrSession.ItemHand` along it; a dive blinks (`XrSession.Blink`); the reveal makes no camera in VR; A is Again and B is Leave in the results; the wrist menu has "Paint match: clock and score". Not tried with a headset: `tests/TO-TEST-BY-HUMAN.md`.

**Pictures.** `tools/paintcheck.sh` windows are 1280x720 (`TC_ENGINE_ARGS="--resolution 1280x720"`: an engine flag after `--` is never seen by the engine). The arena's own lighting (`paint_arena.gdshader`, `ambient_level` 0.2) keeps floor and walls in distinct greys; the reveal hides name tags.

