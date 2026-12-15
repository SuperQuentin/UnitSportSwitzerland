# Smart NPCs (`src/Npc/`)

Who an NPC is, drawn from the place, and the way to a small language model. Plan: `docs/plans/smart-npcs.md`.

Index only: one line per note in `docs/notes/npc/<name>.md`. Read a note only when the task touches its topic;
search with `grep -ril <word> docs/notes/npc`.

- `sheets` — `NpcSheet` / `NpcGroup` from a seed, `NpcPlace` and `NpcMoment`, the weighted tables of `assets/npc/people.json`, what may depend on the clock, the same giver on every peer, why the prompt never names the NPC's language, the `INpcAreas` seam (#2344)
- `model-connection` — `INpcModel`, `HttpNpcModel`, `LocalNpcModel`, the `npcModel` setting (`--npc-model server|local|off|<url>`), what each failure is, measured with the real model (#2344)
