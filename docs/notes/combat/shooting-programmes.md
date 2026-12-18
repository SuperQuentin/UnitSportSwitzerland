# The Swiss shooting programmes (#2499)

At a lane of a 300 m or 25 m range the player can shoot an official Swiss programme instead of the free series of ten. Lanes, aim, sights: `combat/shooting-range`.
A recreation: plain names, no federation or army sign, and the result sheet says it is not an official result.

## Where what is

- `RangeProgramme.cs` (plain C#, `RangeProgrammeTests`): the programmes as data (`RangeProgramme.All`), the state machine `ProgrammeRun` (the clock is passed in), what is called out (`RangeCalls`).
- `TargetFace.cs`: the cards `A5`, `B4`, `RapidPistol` beside the lanes' own, scored by the one `Score(right, up, calibre)`; a hole that touches a line has the higher value.
- `RangeBook` (`Start`, `Next`, `Shoot`, `Advance`) holds a run on the lane; `RangeService` runs it on the server every frame and tells `RunState`; `RangeSession` is the player's side, `RangeProgrammeHud.cs` the
  calls at the top of the view and the result sheet; `RangeParts.HungCard` the cards in the world.

## The four

| Programme | Stages | Passed | Card | Wreath |
|---|---|---|---|---|
| Compulsory 300 m, 20 shots, 85 | A5 5 in 10 min; B4 5 in 10 min; B4 2 then 3, 20 s each; B4 5 in 40 s. Up to 3 sighting shots before stages 1 and 2 | 42, at most 3 zeros | 66 | none |
| Field shooting 300 m, 18 shots, 72 | B4 6 in 6 min; B4 3 then 3, 60 s each; B4 6 in 60 s | no pass mark | 55 | 57, or all 18 on the bust |
| Compulsory pistol 25 m, 20 shots, 200 | 5 without a limit; 5 in 50 s; 5 in 40 s; 5 in 30 s | 120, at most 3 zeros | 175 | none |
| Field shooting pistol 25 m, 18 shots, 180 | 3 x 1 shot in 20 s; 5 in 50 s; 5 in 40 s; 5 in 30 s | no pass mark | 153 | 159 |

The limits are the elite's and seniors', for everybody: the game knows no age. Sources (ordinance SR 512.311 annexes 1 to 3, army document 42.001, the federation's sheets) are listed in #2499.
"All 18 on the bust" is our reading of the limits sheet's "18 Figurentreffer". The numbers are the official ones: do not tune them for the game.

**Ours, not the ordinance's**: the bust's outline (it gives 450 x 500 mm and no more; read off a club's picture of the target), the shapes of the camouflage patches, the ground of A5 and B4 (1.30 m square, the
lane's own card, where the ordinance asks for at least 1.50 x 1.65 m: nothing outside the 1 m hit field scores), 3 s from the first command to the next, the tolerance below. The ordinance has no word that ends a
rifle string, so none is called.

## How it runs

- **Phases** (`RangePhase`): `Sighting` (untimed, the stage's allowance) - go - `Command` (3 s) - `Attention` (pistol only, the ordinance's 7 s) - `Fire` - `Ready` (the hits are shown) - go ... `Done`. A string without a
  time limit (the pistol's first stage) goes straight to `Fire`. Each string waits for the shooter's go, the first of a programme is called at once. `Feuer` starts when it was due, however late somebody looks.
- **The server owns it.** A shot outside `Fire` (or the sighting allowance) is refused and changes nothing. A string ends with its last shot or when its time is over; shots not fired are zeros.
- **Tolerance**: a shot counts up to `RangeProgramme.NetworkGrace`, 0.5 s, after the time on the server's clock. The client starts its clock when "Feuer" reaches it and stops its own gun at the limit, so an honest
  last shot arrives one round trip late. A modified client gains half a second at most.
- **Rapid fire shows nothing early**: during a rapid string the server tells only how many shots are gone; places and points go out when it is over, to the shooter too.
- **The gun**: the normal Fass 90 in any colour, or the pistol; own or lent. With another gun the first go makes the range lend one. A gun that is not allowed ends the programme, so do leaving, death and
  a lost connection: no result. Out of rounds: the range lends its gun and the programme goes on (with other sights, so the monitor warns before the start when the rounds will not last).
- **Idle**: the lane's 180 s count while it waits for the shooter, never while the clock runs.
- **Sights** never drift from a programme's first sighting shot to its end; clicks stay allowed. Their unit stays the lane's own ring (5 cm at 300 m). Before the start the monitor says when the gun has never been
  sighted in: the field shooting gives no sighting shots.
- **Calls** (`RangeCalls`), text only, in the language of the place (`PlaceRules.LanguageAt`) with English beside it: the commands; the seconds gone every 10 s, in single fire every 60 s and every 10 s after 5 min;
  the last 5 s counted.
- **Best result** per programme: `RangeBests.Programmes` in the store's `ranges` section, by `RangeProgramme.Key`.
- **The card** hangs as one node over the lane's own while the programme runs, changed only when the target changes; built once per kind. Its layers lie 9 mm apart (`--zfightcheck` calls up to 8 mm a flicker), the marks in front of them.

## Controls

`range_programme`: G, pad X, VR left X (through `XrPad`), a pill on a phone; read only at a held lane, where doors and gathering (the same key) cannot be used. It goes round the distance's programmes and the free series.
`jump` starts what is chosen and calls each next string or stage. No abort key: leaving the lane ends it.

## Wire

Protocol 109: `AskStart` (a programme), `Unstarted` (why not), and the run's numbers (`RunState.Pack`) at the end of the lane's message. A late joiner needs nothing else: the time gone is in it.

## How hard it is

The shooter models of `RangePlayTests` on a centred gun, 300 runs each (`How_hard_the_programmes_are_in_play`, fixed seeds: it pins the rifle's numbers exactly and the pistol's in bands). Models of a person, not people.
The pistol is shot standing (`RangeAim.Standing`, `combat/shooting-range`): less steady, a breath helps less and for less long, and each shot must be recovered from, so a hurried string costs points. Before that (the
prone hold at 25 m too) the pistol programmes were nearly full marks for anybody.

| Programme | Shooter | Mean | 5 to 95 % | Passed | Card or better | Wreath |
|---|---|---|---|---|---|---|
| Compulsory 300 m (85) | careful | 81.0 | 78 to 84 | 100 % | 100 % | |
| | careless | 64.6 | 60 to 70 | 100 % | 39 % | |
| Field shooting 300 m (72) | careful | 68.2 | 65 to 71 | | 100 % | 100 % |
| | careless | 54.9 | 50 to 60 | | 55 % | 30 % |
| Compulsory pistol (200) | careful | 177.8 (was 198.5) | 167 to 186 (196 to 200) | 100 % (100) | 78 % (100) | |
| | careless | 153.9 (184.3) | 139 to 167 (180 to 188) | 99 % (100) | 0 % (100) | |
| Field shooting pistol (180) | careful | 159.7 (178.7) | 151 to 167 (177 to 180) | | 93 % (100) | 62 % (100) |
| | careless | 140.4 (166.1) | 126 to 152 (162 to 170) | | 4 % (100) | 0 % (100) |
| Free series of ten, 25 m (100, `The_free_pistol_series_at_25_m_is_shot_standing`, 500 each) | careful | 65.5 (92.3) | 53 to 77 (88 to 96) | | | |
| | careless | 41.8 (72.2) | 29 to 54 (66 to 78) | | | |

In brackets: before the standing hold. Every string can be shot in its time: the careful model waits for the sights to settle and still fits the tightest (5 in 30 s) in 96 % of it. The rapid-fire target's
zones are twice as wide as the lane's rings, so the programmes stay kinder than the free series on the precision card.

## Checks

- `RangeProgrammeTests`; `tools/rangecheck.sh` roles D, E, F (`RangeNetProbe.Programme`) on the fixture's 300 m row with `--rangeclock 10` (the programmes' clock ten times as fast, server and clients alike).
- `ROLE=P tools/rangesights.sh`: the pictures, in `test_output/programmes/`; `pistol_settled_*` and `pistol_recovering_*` are one standing pistol shot (not rested), just before it and a quarter second after it.

## Not built

Pistol at 50 m (zone sizes and a pass mark not confirmed), match programmes, age categories, a whole line on one command, spoken commands.
