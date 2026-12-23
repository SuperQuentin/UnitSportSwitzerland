# Smart NPCs (`src/Npc/`)

Who an NPC is, drawn from the place, and the way to a small language model. Plan: `docs/plans/smart-npcs.md`.

Index only: one line per note in `docs/notes/npc/<name>.md`. Read a note only when the task touches its topic;
search with `grep -ril <word> docs/notes/npc`.

- `sheets` — `NpcSheet` / `NpcGroup` from a seed, `NpcPlace` and `NpcMoment`, the weighted tables of `assets/npc/people.json`, what may depend on the clock, the same giver on every peer, why the prompt never names the NPC's language, the `INpcAreas` seam (#2344)
- `model-connection` — `INpcModel`, `HttpNpcModel`, `LocalNpcModel`, the opt-in model download (`NpcModelFile` names the file, `NpcModelDownload`, the settings row behind `NpcModelHost.Offered`, #2377), Apple Silicon's own device rule, the `npcModel` setting (`--npc-model server|local|off|<url>`), what each failure is, `local` (job object ends the server with the game, the game's own GPU choice, `--npc-model-check`, `tools/npc-local-check.sh`), measured with the real model (#2344)
- `conversations` — Chat with a giver (#2345): the plain-C# core in `src/Npc/Talk` (validator, the prompt in two requests, the invented-number rule, warm-up, patience, memory, written small talk `assets/npc/talk.json`, news as small talk, planner, engine), `NpcTalk` and its RPCs, who writes the text and why a client's text is untrusted, no waiting (prepared greetings and replies), the checks and the server's `--news-url`
- `llama-build` — `tools/build-llama.ps1`: the Windows `llama-server.exe` of KRAFTON's llama.cpp fork (Vulkan, static, one exe, licences, `-BuildShaderc`), what `release.sh` ships in `bin/llama/`, Vulkan vs CUDA measured (speed, VRAM, package 13 MB vs ~750 MB, cards), the empty-shader-cache first start (26-34 s, stalls), traps (#2377)
