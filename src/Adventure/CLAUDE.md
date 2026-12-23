# The Adventure layer (`src/Adventure/`)

Per-player progress kept by the server, the adventure events, quests; the Journal and the quest HUD are
in `src/Ui/` (`AdventureLog`, `QuestsPage`, `QuestTracker`, `QuestToasts`). Plans: `docs/plans/adventure-*.md`.

Index only: one line per note in `docs/notes/adventure/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/adventure`.

## Architecture

- `progress-store` — `SectionKey<T>` declared in each system's own file, `Get` / write / `Touch`, versioned sections that migrate themselves, unknown and newer sections kept raw, the file envelope (`AdventureBook`)
- `service` — `AdventureService` at World/Adventure: server keeps progress (offline the client, peer 1 key `local`), keyed by the proven PlayerKey or `acct:<id>` on `--accounts required`, session progress until proof, `Active(peer)` off in a BR round, `SectionSync` 4 Hz, 5 s saves, the server API other plans call, `TrackedTarget` and `TrackPlace`, `SyncsItself` / `Loaded` / `Saving` for plans with their own sync, protocol 50 (51 with places)
- `adventure-events` — raise on the server only, after writing your section; new events are records in the raising plan's file; the shared set; the bus drops inactive peers'
- `quests` — quests are catalog data; step kinds and their plans (offered only when those run), `QuestEngine` rules, rewards applied once (cash to the account), hand-overs checked by place, sources, the checks' `ProbeQuests`; places are canonical POI ids, reached by finding them
- `rewards` — rewards (#1227) computed per tile from the coarse terrain, POIs and roads, never stored; ids anchored to 10 m cells or POIs; claims checked against the server's own placement and the body's server position; Luxurious editions every 1 August; the wire and the client's drawing
- `chests-and-seals` — the four tiers' loot (`Roll` and `Chance` share the table, pity, duplicates to crystal), the opening ceremony, the five seals in `SealBook` (co-op within 60 m, forgotten after 10 min), guides led by the server on the shared clock
- `collectibles` — edelweiss picked by the gather hold (progress, not items), offered five at a time at crosses and chapels for the stamina plan's `"stamina"` reward, cairns per canton, the fauna page
- `trials` — trials made from their id (run, glide), timed and paced by the server, par and medals, the per-server board, ghosts; the plan's drive, downhill and ride are follow-ups
- `photo-spots` — the 30 curated views for review (checked against the terrain), the server's judge, viewpoint spots
- `reward-gadgets` — Bergkristall, the treasure detector, the travel flag, the bottled gust, the Alpine set (ItemId 400-410)
- `travel` — the travel network (#1226): points, two-tick unlocks, Free / Network / Off, `MayTravel` and its refusals, trips (charge, `Arrived`, curtain), GA and half-fare cards, signs, the board, bots, protocol 52
- `fares` — `assets/adventure/fares.json`: SBB distance tariff × 1.25, ship tariff, cable-car lines, card discounts and prices, the "verify" values
- `pins` — `PinBook` (30, notes, icons), placed on the map (right click, pad X, "Pin the centre"), server-checked, shared with the party (`PartyPinsState`, `Parties.StateSent`)
- `compass` — `Ui/CompassStrip` + `ICompassSource` (BR and free roam), redraw on change only, the VR watch bezel; the target marker (edge ellipse, a target behind points down); the guiding gust (N, palm up, shader, settings)
- `versteckis` — hide-and-seek as village props (#1268): `VersteckisManager` (lobby, rounds, rotation, Serve* paths, 4 Hz checks with a 1 s speed window, `InterestService.Withheld` in Hide, equal pay), `VsGround`/`HidePlan` decor and objectives from the tiles, `VsDisguise` mesh swap, `VsHud`, protocol 57, `--versteckischeck`, `tools/versteckisnetcheck.sh`, `tools/versteckisbotcheck.sh`
- `together` — the together rule (party, 60 m, cap 3), the group yield (gathering, harvest, fishing, rare finds, quest cash), the week's chest and the punch card (#1266)
- `errands` — errand givers at huts, stations and landings, the dialogue, the daily Postkarten (8 per 5 km cell per Swiss day, 3 a day), the friend bonus, canton reputation (#1267)
- `relief-driver` — the relief driver card (#2394, trains first): a station master's timetabled trip leaving in 4-15 min (`Relief`, `ReliefTimetable`), held for the holder by `TrainService.Reserve` (no AI copy, no other driver), taken with the cab's engine switch, paid base × the trip's score (`TrainService.Driven` → `TrainTripDriven`), lapsing unpaid at the departure + 90 s
- `world-events` — a cow loose, a lost hiker, an avalanche burial, a small forest fire (#1339): `WorldEvents` planned by the server near players, `Help` as the one server path (players and bots), rewards and titles, the hiker's Postkarte, `--world-events off|rare|normal`, `--worldevent`
- `links` — hands and the rope (`LinkBook`, `Tether`, belays, `ArmHold`, `RopeNode`), the leg-up, two-handle gates, roped chests, hidden crevasses (see `crevasses`)
- `crevasses` — the hidden crevasse (#1372): `Crevasses.At`, the owner-only `CrevasseNode` slot with its own collision layer, the terrain layer out of the body's mask, `PoseKind` 9 (`PoseCrevasse`), the rope catch over the lip and the haul, climbing out, the rescue, `StaminaWatch` skipping it, `--crevasses off|on`, `--crevassecheck`, `tools/crevassenetcheck.sh`
- `fondue` — the shared pot: spots, ingredients, la huit, dips, the lost bread and its forfeit, `--forfeits`, `--fondueseed`
- `mentors` — milestones, newcomer and veteran, the eight `GarmentStyle.Together` cosmetics, titles
- `story-runtime` — the main story on the quest engine (#2445): `StoryChain` (missions in order, `Next`, endings and resume), `StoryMission` (start point, hour window, area, flag conditions, actors, the phone's call), Talk / Cutscene / Choice / Ride / EscortNpc steps, checkpoints and `When` on any step, flags in the quests section, the next point (tracked target, glacier blue), co-op credit (full, helped, opt-in invite), `StoryHooks` for dialogue and cutscenes, `PhaseOf` / `ActorsFor` for phasing, `--story off`
- `story-cast` — the story cast (#2483): `StoryCast` (who, ages, homes, voice slots, idles, where between missions by story and hour), phasing (`StoryPhasing.Fill`/`PhaseHost`: an attempt's actors for its host and joined members only, sent per player by the server, no collision), the escort walked by the server, the talk's place, `StoryActors.NodeOf`/`FigureOf` for dialogue and cutscenes, props as cast rows, looks and the viewer's "Story cast"
- `story-dialogue` — the story's talks and babble voices (#2564): writing a scene (`StoryScenes.Main`: lines, conditions, 1-3 choices, flags, jumps), the server's beat by beat check, the panel's keys on every device, what party members see, `Caption` for cutscene subtitles, `StoryVoices`, protocol 110
- `story-cutscenes` — the story's cutscenes (#2622): writing one (`StoryCutscenes.Main`: stage, marks, shots, camera keys, lines, acts, cards), the shared start and its time limits, what the player takes and gives back, skipping (hold, Esc / B twice), VR's framed picture, protocol 114
- `prologue` — the main story's first three missions and the walk-away ending (#2659): where each scene plays, the rules it keeps, `--prologuecheck`, `tools/playtest.sh story`
- `story-banter` — beside the steps (#2662): lines said on the way (`BanterLine`), a lent load, the guide's rope (no crevasse under it), the ringing call (`StoryPhone`, a local invite), a name not told yet, the Journal's story line, an ending that opens its mission again and pays once.
- `rephotography` — an old photo taken again (#2639): adding one (`OldPhotos.All`, `tools/oldphoto.sh`, `RephotoStep`), the ghost in the phone's camera app, the server's judge, then and now and the kept pair, the estimated ice of 1957 and its sources, where the Aletsch region is
- `alcohol` — a real blood alcohol level (#1271): `Bac` (grams, absorption, Widmark, elimination), the `alcohol` section, effects on the intents (lag, drift, stumbles, no climbing, passing out), the electronic and single-use breathalyzers, `--alcohol off|mild|real`, protocol 61

## Commands

- `commands` — `--systems ...,adventure`, `--adventure-test`, `--adventure-dir`, `--journal`; `--adventurecheck` (quick) and `tools/adventurenetcheck.sh` (net); `--pois fixture|<file>`, `--placescheck` (quick) and `tools/placesnetcheck.sh` (net); `--adventure-travel`, `/travel`, `/pin`, `--navcheck` and `--travelcheck` (quick), `tools/navnetcheck.sh` (net); `--rewardspots fixture|<file>`, `--rewardcheck` (quick) and `tools/rewardnetcheck.sh` (net); `--givers fixture`, `--errandcheck` (quick) and `tools/errandnetcheck.sh` (net); `--alcoholcheck` (quick) and `tools/alcoholnetcheck.sh` (net); `--story on|off`, `--story-test`, `--storycheck` (quick) and `tools/storynetcheck.sh` (net)
