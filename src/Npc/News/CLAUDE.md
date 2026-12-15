# NPC news (`src/Npc/News/`, `tools/NewsService/`)

Same-day Swiss news as checked facts and daily line packs (#2347, step 5 of `docs/plans/smart-npcs.md`).

Index only: one line per note in `docs/notes/npc/<name>.md`.

- `news-sources` — every source looked at: feed, licence, limits, why it is on, off or not built; ask the publisher before turning a grey one on
- `news-service` — the worker: sources and their periods, parsers as pure functions on fixtures, the model step, packs, how it is deployed
