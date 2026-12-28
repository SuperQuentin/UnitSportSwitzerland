# Playtest suite: scenarios a person judges, in batches or with Claude live (#751, #844)

Some things only a person playing can judge: how a crash looks, how a bus turns, whether a dance
loops cleanly. The playtest suite runs such **scenarios** one after another in **one** game and
records each **verdict** in a committed ledger that knows when the verdict has gone stale. Two ways
to use it:

- **Batch** (default, #844): the player goes through many scenarios (or free play) alone, noting
  what is wrong with F12; the whole session is recorded (`playtest-recorder`); Claude reads the
  bundle afterwards, reproduces and fixes offline; the player then retests only what is due.
- **Live** (#751): the player talks to a Claude Code session that changes the running game
  (one-off tuning: a knob, a tunable, a node property).

## Run it

```
tools/playtest.sh [batch] [course]   # builds, plays fixture:<course> (flat) with --playtest --playtest-batch --playtest-record
tools/playtest.sh retest [course]    # the same with only the scenarios due (failed, stale, never played)
tools/playtest.sh live [course]      # the live loop: then `claude` in this checkout, /mcp lists unitsport-playtest, /playtest
tools/playtest.sh airport short      # the guided airport playtest at Geneva (or long; both without a word)
tools/playtest.sh pending            # what is due: never played, or the covered code changed since
tools/playtest.sh last | report [dir] | topview [dir] ...   # the newest session; its report again; its top view
```

### The batch loop

1. **Play**: Validate or Fail each scenario (Fail's text, or the next line, is a note); the next
   one due starts by itself. F12 notes anything, anywhere ("What's wrong?", stamped with the time,
   the place, a screenshot and a top view). Free play records without a scenario. **End session**
   (panel) writes `test_output/playtest/sessions/<time>/report.md`.
2. **Fix**: in Claude Code, "read the report and fix what I noted" (`/playtest`, the skill's batch
   section): it reads the report, the notes' pictures, `--topview` windows, `events.jsonl`, writes a
   headless repro when it can, fixes, and lists what to retest.
3. **Retest**: `tools/playtest.sh retest`. A fix changes the covered files' hash, so its scenario
   turns stale and is due again; a FAILED one stays due until validated.

- **One PR's scenarios, on real terrain** (#1292): `--playtest-only <id prefix>[,...]` keeps only the scenarios
  whose id starts with one of them; with `--at E,N` and `--chunks <dir>` the run loads through the loading
  screen like any play launch: `<godot> --path . -- --chunks D:/.../terrain_chunks --at 2499794.3,1117466.5
  --playtest --playtest-batch --playtest-record --playtest-only pr1327`.
- Debug builds only: `src/Playtest/**` and the `PLAYTEST` symbol exist only in the `Debug`
  configuration (the csproj), so exports never carry the server. It starts only with
  `--playtest`, offline, on `127.0.0.1:7801` (`--playtest-port N` otherwise; `.mcp.json` names 7801).
- **Panel**: F10, a pad's L3 + R3 together, VR the same through XrPad (no typing in VR yet). The
  panel holds the scenario list (✔ validated, ✖ failed, ↻ stale, ● pending), the instructions and
  checklist, Validate / Fail / Reset, and the chat with Claude. Closed, a card top right keeps the
  checklist and Claude's last line. Fail takes the text in the box as the reason. Recorded, a row of
  Note / Top view / Free play / End session (a pad's way to note and see the top view); in batch
  mode the chat is hidden and the box takes notes.
- **Keys** (recorded): F12 note, Shift+F12 top view, Ctrl+F12 stop and scrub it (`topview`).
- Scenarios needing another fixture course relaunch the game on it when picked (same panel, same chat).

## What Claude can do (MCP tools, `PlaytestDirector.Tools`)

`session_report`, `topview` and `note` when the session is recorded (#844);
`wait_for_player` (long-poll: the player's messages and verdicts), `say`, `status`,
`start_scenario` / `reset_scenario`, `set_param` (scenario knobs), `list_tunables` / `set_tunable`
(`[Tunable]` statics, `Core/TunableAttribute`), `node_get` / `node_set` (any Godot property of any
node; `player`, `scenario:N`), `run_command` (chat commands), `screenshot`, `log_tail`, and
`restart(rebuild)`: saves the scenario and chat to `user://playtest_resume.json`, quits, and
`tools/playtest.sh relaunch` rebuilds (`test_output/playtest/build.log`) and starts the game again
with `--playtest-resume`, which reopens both (and `--playtest-record` the same bundle). Running C# sent over the wire (Roslyn, Harmony
hot-patching) is not built: it needs the user's explicit go-ahead, being remote code execution.

## Write a scenario

A static method returning `PlaytestScenario`, tagged `[PlaytestScenario("id", "Title", "Category")]`
(found by reflection, as `[Showcase]`; `src/Playtest/Scenarios/`):

- `Setup` builds it with `PlaytestContext`: `Drive(kind, at, yaw)`, `Place(kind, at, yaw, kmh)`,
  `PutPlayer`, `Own(node)`, `At(ahead, right)` (relative to the stage: where the session started),
  `Course(x, y)` (fixture course coordinates), `Param`. Everything placed is removed by the next
  scenario; a vehicle the player drove off in goes too.
- `Covers`: repo-relative globs of the code the verdict is about (`!` excludes; `.uid` and
  `CLAUDE.md` never count). Name what the player judges, not everything on the way: covering
  `FootPlayer.cs` makes the verdict stale on every player change.
- `Course` when it needs one (`junction`, `hairpin`...), `Params` for knobs Claude may turn.
- A feature PR whose look or feel no check can judge adds one (category `PR #N`).
- `Flags`: launch flags the scenario needs, as `--flag value` pairs in one list. A game that lacks one is relaunched with it
  (like `Course`; `PlaytestLedger.HasFlags`/`WithFlags`), so a scenario never fails for a missing system.

### The Adventure phase 3 set (`adv3-*`, #1390)

`src/Playtest/Scenarios/Adventure3Scenarios.cs` (helpers in `Adv3.cs`), category "Adventure phase 3": one scenario per phase 3
feature (together hands, fondue, two crevasse scenarios, errands, world events, alcohol, Schwingen, flag swinging, alphorn, Steinstossen,
fireworks, Fasnacht Luzern and Basel, Sechseläuten, Chalandamarz, 1 August, Zibelemärit, Escalade, Christmas market, Désalpe). They turn
the matching sections of `tests/TO-TEST-BY-HUMAN.md` (which stay until a person has tested them) into a batch: `tools/playtest.sh`
(or `retest`) plays them in one game. They share `Adv3.Flags` (the check-only festival `--festival test`, the adventure systems, the fixture
POIs and givers, scratch progress in `test_output/playtest/adv3`), so the first one relaunches the game once. Each scenario sets the
festival's date with `OccasionManager.OverrideDate`, the clock with `/time set`, gives items and Batzen, and stands the player at the spot.
A stand-in Partner (peer 2, a body that stands still) replaces a friend where one is needed; what really needs a second client, the real
map (glacier look, Höhenfeuer, lake fireworks, echoes, slopes and forest for the world events) or a headset says so in its text and stays
in the TO-TEST list. Quick check: `--playtest --playtest-smoke ...` with the adv3 flags (`tools/lib/checkmap.txt`).

### The London set (`london-*`, #2239; the deploy batch, #2183)

`src/Playtest/Scenarios/LondonScenarios.cs`, category "London, Ontario (#2183)": twelve scenarios a person judges in a
minute or two each, the batch that gates London's server deploy. They cover:

- the jump from Bern by the town search;
- Dundas St downtown (far-side heads, no red-and-amber, walk heads);
- the all-way stop at Colborne and Victoria in Old North;
- a right on red;
- a leading dual left on 4-section heads at Richmond and Oxford, and Highbury Ave N's BRT junction (own left head, the
  transit pair and its TRANSIT SIGNAL plaque);
- English shop fronts and venue radio on Richmond and Dundas;
- an LTC bus at King and Wellington;
- walkers on Dundas's sidewalks;
- the Forks at golden hour (20:27 EDT, `--time 2.45`);
- the towers from the Forks;
- Toronto time on the phone;
- Old East Village's and White Oaks' houses.

Each checklist cites the plan's Ontario sources (OTM Books 5, 11, 12, 15; HTA). Each scenario relaunches at its own
`--at lat,lon` on the published terrain: `--chunks D:/UnitSportSwitzerland/terrain_chunks`, with London in its
`_cube` sibling's `regions/london` (`tools/region-publish`). Every launch uses `--date 2027-07-15`, `--sun real`, no
occasions and a clear sky; `--time` is Swiss, so 18 is noon in Toronto.

`tools/playtest.sh london` (`london retest`) builds and starts the batch in Bern with `--playtest-only london-`
(`CHUNKS=` overrides the terrain). Each spawn is checked headless with `--playtest --playtest-smoke --playtest-only <id>`
plus the scenario's flags: the player must come down on its feet there.

These are not scenarios:
- bots in London: a two-client check, `tools/botlondoncheck.sh`;
- pad, VR and server rows: they stay in `tests/TO-TEST-BY-HUMAN.md`.

### The airport set (`airport1-*`, `airport2-*`, #3137)

`src/Playtest/Scenarios/AirportScenarios.cs` (helper `AirportStage.cs`), category "Airport (#3137)", in the order one walks Geneva's
airport. `tools/playtest.sh airport short`: a passenger's way in about 15 minutes (road signs, car park, check-in, the way to the
gate, boarding, arrival). `airport long`: the footbridge, rental, the guard, the French sector, lifts, the cabin, the bus, on foot to the stairs, the bridge,
a take-off, the ramp, the runway, a taxiway, the fire engines, the tower, a cockpit, the night, de-icing and
snow ploughs. `retest` after either plays those due.

- One launch for all: no scenario relaunches the game. Every checklist line is one question.
- **The map**: the published Switzerland (`D:/UnitSportSwitzerland/terrain_chunks_cube`) holds no Swiss leaves and no airport network yet (`tools/region-publish`, #3187), so the launcher
  uses the test leaves of Geneva (`LEAVES=`, `GLOBE=` override) and says so when they are missing. Once the publication has the
  network, change only the launcher. There is no other airport in those leaves: a flight ends near its city or back at the airport.
- No gate, flight or hour is written down: `AirportStage` finds the terminal, the flight that boards next and its gate, and runs the
  clock at 8x when it must wait. So a setup can take a minute or two.
- **Adding a step**: ids go up in tens; take a number between, say `airport1-15-kerb`. `AirportStage` has the places (street, hall,
  security, a counter, a car park, a stand, the runway, a taxiway, the tower) and the flights (`AtTheGate`, `BesideAnArrival`, `AtABusGate`).
- Headless: the launcher's flags with `--playtest-smoke` instead of `--playtest-batch --playtest-record` sets every one up in turn.

## Ledger

`tests/playtests/<id>.json`, one file per scenario (no merge conflicts between people): verdict,
who (`git config user.name`), when, commit, the covered files' hash (SHA-256, CRLF folded) and every
earlier note. Status: no file = pending; hash differs = stale; else the verdict. Commit the files
with the work they judged.

## Checks

`--playtestcheck` (quick, no world): ids, every cover glob matches a file, MCP over real HTTP
(Origin/Host refusal), ledger round-trip. `--playtest --playtest-smoke --world fixture --chunks
fixture:flat` sets every flat-course scenario up in turn. Tier 0: `PlaytestTests` (protocol,
transport, globs, staleness). The smoke run found the deck walk (now `PlayerDecks.Physics`) reading a freed bus's
deck (fixed: skip a deck whose host is gone until the next refresh).
