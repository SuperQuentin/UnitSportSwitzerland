# Shooting at a range: lanes, aim, scores (#2407, stage 3)

Where the ranges stand, their models and their sight lines: `terrain/shooting-ranges`. This note is what a player does there.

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
- **The aim** (`RangeAim`, in ring widths, so the same at every distance): the sight sways 6 rings loose and 2.5 with the breath held (6 s of breath, 4 s to get it back), a shot kicks it and
  strays 1 ring. No weapon spread: `spreadDeg: 0` and `RangeAim` are used in `RangeSession` alone (`Combat_keeps_its_spread`). Simulated shooters, 500 series each: careful mean 91.3 (5 to 95 %: 87 to 95),
  careless mean 71.1 (65 to 77). These are models of a person, not people.
- **The sight picture**: a field of view where ring 1's radius is a fifth of half the picture, never under 1 degree (`Camera3D`'s least), a foresight ring a third wider than the black. A held lane's target gets a round black disc over the
  eight-cornered one long ranges are drawn with, and the compass is hidden while the eye is at the sight (`RangeSession.Sighting`).

## Trust

The client traces its own shot, as in PvP, and tells where it met which lane's card. The server takes it only from the holder, with the lane's gun in hand, no faster than the gun fires (burst of three), in
an open series, with finite numbers on the card and a lane that has a target; then it works out the ring itself. No score is ever on the wire from a client. A modified client can still claim good places, as it
can claim hits in PvP.

## Wire

Protocol 108. Asks: `AskTake`, `AskNext` (limited per peer), `AskLeave`, `ToldShot`. Told: `Lane`, one lane's whole state, on change and when a peer comes within 500 m of either end (600 m to forget), so a late joiner
needs nothing else. Best series per distance: the adventure store's `ranges` section.

## Bots

`ServerTake`, `ServerNext`, `ServerShoot`, `ServerLeave`: the same checks. No brain uses them.

## Checks

- `RangePlayTests` (unit); `tools/rangecheck.sh` (net): three clients on the flat fixture with made-up ranges (`--rangefixture`).
- `CHUNKS=<real tiles> tools/rangeshots.sh` (`RangePlayShots`): the pictures, Cartoon and PS1, of a shooter and of a second client beside it, on real ranges.

## Known gaps

- `PlayerHits` traces a standing capsule for a player lying down.
- VR aims by the hand's turn geared down 1:33, the point drawn on the monitor's target; never tried in a headset.
