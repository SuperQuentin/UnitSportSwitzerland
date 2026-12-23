# Character sheets and groups (#2344)

Plan: `docs/plans/smart-npcs.md` step 2. Code: `src/Npc/` (plain C#, tier 0: `NpcSheetTests`), data: `assets/npc/people.json`. No model is involved: a sheet is drawn from a seed and the place.

## How a sheet is drawn

- `NpcPlace.At(pos, canton, language, pois, areas?, cover?)` turns a point into **tags** (`canton:VS`, `lang:fr`, `near:lake`, `alt:mid`, `settled:village`, `cover:forest`, `area:...`) and the **names** round it (`{peak}`, `{lake}`, `{place}`...). `NpcMoment` adds `season:`, `time:`, `day:`, `festival:<occasion id>` (the occasions the world runs, not a player's own choice of them).
- `NpcSheet.Draw(seed, place, moment, tables)` picks a row per field by weight among the rows whose `if` / `not` tags and age fit. Later fields see the earlier ones (`status:`, `job:`, `trait:`, `group:`, `giver:`).
- **Every field has its own roll** (`NpcTables.Roll(seed, field)`): a row added to one table does not reshuffle the others.
- **The person never depends on the clock.** Name, age, job, home, traits and opinion come from the seed and place; mood, goal and topics change with the day, the activity with the part of the day. `NpcTables.Problems()` (a tier 0 test on the shipped file) refuses a `season:` / `time:` / `day:` / `festival:` tag in a table of the person.
- `NpcPeople` is the game's side: the tables read once, `Now`, `Of(giver)`.

## The same on every peer

A giver's sheet (`NpcSheet.ForGiver`) depends on its id, the POI catalogue, the calendar and the area data, which every peer has alike; its surname, title, greeting and trade are those `GiverNames` already shows. **The cover is not**: it needs the tile, so it is never passed for a giver. `ErrandDialog.Sheet` holds it while the dialogue is open; the errand lines are still `ErrandLines`; the Chat choice (#2345, `npc/conversations`) is where the sheet speaks: its person line and day line open every prompt, and its tags pick the written small talk.

## Groups

`NpcGroup.Draw(seed, place, moment, size, tables)`: the group first (family, colleagues, club, regulars, friends, hikers), then each member from it. All share home, language, status, the day's topic and the activity (they stand together); a family its surname, colleagues their job. Roles are filled in order and the last one repeats, so a family of three is mother, daughter, father. The youngest is 16: there are no child figures.

## `people.json`

`{ "text", "w" (weight), "if": [...], "not": [...], "age": [min, max] }`. Every `if` must hold; `"near:hut|near:pass"` is either. A text with `{castle}` is only drawn where a castle has a name. A text may come twice under different `if`s, to weigh more there. Traits of one `kind` exclude each other. `giver:any` is every errand giver. No comments: Godot imports the file as JSON. A festival tag means it runs somewhere in the country, not here: use it for what people talk about, never for what they do.

## The prompt

`ForPrompt()` is the person on the first line and the day on the second, so the model server reuses the first. Measured on Raon-1 nano (Dec 15 2026): with "your own language is French; you speak English here", all four French-speaking characters of the first six answered in French; with "You speak only English, every word of it; the one exception is your hello" 30 of 30 answered in English. **So the prompt never names the NPC's own language** (the `Language` field stays, for the game). The model then rarely says the greeting word itself: step 3 should put `Greeting` in front of the first line in code.

## For the neighbourhoods (#2346)

Implement `INpcAreas.At(GlobalPos)` and set `NpcPeople.Areas`. Its tags arrive as `area:<tag>`; add rows with them to `people.json`. The figures may give topics and moods, never a person's traits or job by income or education.
