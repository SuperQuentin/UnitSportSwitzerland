# Shooting at a range: lanes, aim, scores (#2407, stage 3)

Where the ranges stand, their models and their sight lines: `terrain/shooting-ranges`. This note is what a player does there.
The official Swiss programmes shot on the same lanes: `combat/shooting-programmes`.

## Who does what

- `RangeService` (`World/Ranges`, on the server, every client and offline): who holds a lane, the series, the scores. All rules are in plain C#
  (`RangeBook`, `RangeSeries`), tested without Godot (`RangePlayTests`).
- `RangeSession` (client): the prompt, the posture, the aim, the shot, the marks on the real target, the line under the shooter's name.
- `RangeMonitor`, `RangeSight` (`RangeHud.cs`): the panel with the numbered hits, the sight picture.
- `FootPlayer.Range.cs`: `AtRange`, `PoseProne` (PoseKind 11, 50 m and beyond: where there is a mat). No prone posture existed; standing with a pistol is the usual `ShoulderAim`.

## Rules

- **One shooter a lane, one lane a shooter.** Firing points within 1 m of each other (two ranges sharing a pad) count as one. Taken within 4 m, lost beyond 3 m, on death,
  a vehicle, a disconnect or 180 s without a shot (`RangeBook.Check`, four times a second). A closed lane gives no prompt and is refused.
- **The gun**: the own one when a fitting gun with a round is in the hand (hunting rifle or any Fass 90 when lying, pistol when standing, `RangeBook.Fits` through `Fass90.Family`; a lent one is the olive Fass 90 from 100 m, the hunting rifle at 50 m, `RangeBook.Lent`; it spends its own rounds and stays a gun that
  hurts), else the range lends one, free of rounds. Out of rounds: the range lends one and the series goes on.
- **The lent gun is never an item.** It is a field of the lane's hold on the server and `HeldItemId` on the body, set by `RangeSession.Present` in place of the inventory's. Nothing to
  drop, store, trade, save or make room for; `The_lent_gun_never_touches_an_inventory` pins that. Its shots send no hit and `ItemEvents.RelayHit` refuses a forged one.
- **Several distances from one pad** (common): the prompt offers the nearest, and once that one was shot, the next distance at the same place.
- **Sighting shots** are free and only the last ten are shown; `jump` starts the series of ten, 100 at most. A shot on a neighbour's card is a miss for the shooter and nothing for the neighbour.
- **The aim** (`RangeAim`, in ring widths, so the same at every distance with the same stance; `RangeAim.For(distance)` picks the `Hold`): lying on the mat (50 m and beyond, `RangeAim.Prone`) the sight sways 6 rings loose and 2.5 with the breath held
  (6 s of breath, 4 s to get it back), a shot kicks it 6 rings up, back within half a second, and strays 1 ring. Standing with the pistol (25 m, `RangeAim.Standing`, #2499) it sways 8.5 rings loose and
  7 held (3.5 s of breath, 5 s to get it back), the hand trembles too fast to follow, a shot strays 2.5 rings (the trigger), and **the sights must be found again after each shot**: the muzzle flips 9 rings
  up and a little right, coming back at 1.3/s, and the sway is 4 rings wider just after it, settling at 0.8/s (off the unfired hold by about 7 rings at 0.25 s, 3 at 0.75 s, 1.2 at 1.5 s, 0.3 at 3 s).
  The recovery is part of `Step`'s answer, so it is in the view (the sight picture wanders with it) and, in VR, in the sway laid on the hand's aim and on the monitor's dot, as the rest of the sway.
  No weapon spread: `spreadDeg: 0` and `RangeAim` are used in `RangeSession` alone (`Combat_keeps_its_spread`). Simulated shooters, 500 series each: 300 m careful mean 91.3 (5 to 95 %: 87 to 95),
  careless 71.1 (65 to 77); 25 m on the pistol card careful 65.5 (53 to 77), careless 41.8 (29 to 54) (lying, as before #2499, they made 92.3 and 72.2 there). These are models of a person, not people.
- **The sight picture**: a field of view where ring 1's radius is a fifth of half the picture, never under 1 degree (`Camera3D`'s least), a foresight ring a third wider than the black. A held lane's target gets a round black disc over the
  eight-cornered one long ranges are drawn with, and the compass is hidden while the eye is at the sight (`RangeSession.Sighting`).

## The sights (#2498)

A gun at a range is not sighted in. The player fires sighting shots, reads on the monitor where the group sits, and clicks the sights until the hits are centred.

- **Numbers** (`RangeZero`, plain C#, `RangeZeroTests`): all in ring widths, so every distance is as hard. Zero error = where the hits sit off the sight; correction = clicks, 15 each way, one click one ring, **clicking right moves the hits right, up moves them up**. `RangeZero.Offset` = error + clicks, added in `RangeSession.Fire` where the stray is; the sight picture never shows it. In VR the shot gets it too. `Rested` (checks) leaves it out; `RangeSession.ForcedError` sets a known error for a check (the clicks still count).
- **Per gun and distance**: kept by the gun's serial number (`items/gun-serials`) and the lane's distance, on the player's own machine, `user://range_zero.json` (`RangeZeroBook`, `RangeSession.Book`): written on a new gun, a shift, leaving the lane and 1.5 s after the last click, never per frame; bounded to 300 guns, the longest unseen forgotten; a missing or damaged file is an empty book, every number is clamped on load. The range's lent gun has a fixed number per range and lane, so it is the same gun for everyone and each player has their own zero for it.
- **A gun new to the player is fully out**: 6 to 9 rings in a random direction, rolled once and saved at once (leaving and retaking the lane never rerolls it), and it stays so until the first click. A shot that misses the card says which way it went ("Last shot off the card, high right"), or the first one could not be corrected.
- **Light drift** (after the first click): about 1 ring after 20 min on the lane since the last shift; 1 to 2 rings on coming back from another range or after 10 minutes away (the game closed counts: UTC clock, a clock set back is no absence), once per absence; never more than 3 rings from where the clicks were last changed, however long the absence; never during a scored series, a due shift waits for the next sighting shots (`RangeSeries.Scores(phase)` is the one question "is a scored shot under way", so a programme with stages and no sighting shots changes it in one place).
- **Setting** "Sight drift: Light / Off" (Gameplay, `GameSettings.SightDrift`). Off: every gun always shoots centred (`Offset(false)` is (0, 0)), nothing is rolled or shifted, the sight keys do nothing and their prompt rows are hidden, the monitor says "Sights: centred (drift off)"; the stored error and clicks stay untouched for when it goes on. Changed at a held lane it takes effect at once, both ways, and a gun never rolled while it was off is rolled when it goes on (`RangeSession.ResolveZero`).
- **Monitor**: "Sights: 2 right, 1 up", "Group: 3 right, 1 up of centre" (the mean of the shots since the last click, in clicks; the group is read in the sighting shots), the gun's number on the title row ("No." or "Lent No."), and after a shift "Sights may have moved" in amber on the group line until the next shot. The panel stays above the lane prompts at 1600x900 (face radius 80). Strings are made on change only.
- **Controls** (`sight_left/right/up/down`, read only while a lane is held; the prompt column shows one row per axis with two key caps, "Move hits left / right [Left / Right]", the action name `a/b` being `PromptBar`'s two-key form; a phone gets four rows, one button each, and `TouchControls.MaxPills` is 6 for them): keyboard the arrow keys, pad the D-pad, VR the right stick (`XrPad` makes it the whole D-pad at a lane, and the snap turn is off there). Why these: arrows and the D-pad mean nothing else at a held lane once the phone (Up, `PhoneController`'s blocked test) and the emote wheel (D-pad up) stay away from a lane, and the quick wheel / inventory cannot open there (`UsablePlayer` is null while `GameBusy`); every other key and button is taken (`E` leave, `Space` series, `Shift` breath, mouse aim and shoot). Shown through `InputHints` in the key list (two rows), in F1 help; click sound `SfxSynth.Tick` (already in the sound player), a short rumble. Touch: the key list's rows are the touch controls where the ranges are playable; not tried on a phone.
- **Not changed**: combat outside a held lane (no zero error anywhere else), the wire (the client traces its own shot), bots (placed by the server, no sights).
- Checks: `RangeZeroTests` (signs, cap, time, absence, series, off, damaged file, persistence, the simulation below), `tools/rangecheck.sh` (`RangeNetProbe.Correction`: the lent gun's number, a new gun 6 to 9 off, a known error and the matching clicks land where aimed, the limit, off the card, leaving and coming back, the file, and a dropped gun new to the one who takes it).
- Simulated careful shooter, 300 m, series of 10 (100 at most), 300 each (`A_careful_shooter_is_hardly_hurt_by_light_drift...`): centred 91.4; 1 ring off 89.3 corrected / 88.7 uncorrected; 3 rings off 89.4 corrected / 73.5 uncorrected; a new gun 6 to 9 off 89.9 after up to 3 rounds of 5 sighting shots / 29.9 uncorrected.

## Trust

The client traces its own shot, as in PvP, and tells where it met which lane's card. The server takes it only from the holder, with the lane's gun in hand, no faster than the gun fires (burst of three), in
an open series, with finite numbers on the card and a lane that has a target; then it works out the ring itself. No score is ever on the wire from a client. A modified client can still claim good places, as it
can claim hits in PvP.

## Wire

Protocol 108 (109 with the programmes). Asks: `AskTake`, `AskNext` (limited per peer), `AskLeave`, `ToldShot`. Told: `Lane`, one lane's whole state, on change and when a peer comes within 500 m of either end (600 m to forget), so a late joiner
needs nothing else. Best series per distance: the adventure store's `ranges` section.

## Bots

`ServerTake`, `ServerStart` (a programme), `ServerNext`, `ServerShoot`, `ServerLeave`: the same checks. No brain uses them.

## Checks

- `RangePlayTests`, `RangeZeroTests` (unit); `tools/rangecheck.sh` (net): three clients, then three more for the programmes, on the flat fixture with made-up ranges (`--rangefixture`).
- `CHUNKS=<real tiles> tools/rangeshots.sh` (`RangePlayShots`): the pictures, Cartoon and PS1, of a shooter and of a second client beside it, on real ranges.

## Known gaps

- `PlayerHits` traces a standing capsule for a player lying down.
- VR aims by the hand's turn geared down 1:33, the point drawn on the monitor's target; never tried in a headset.
