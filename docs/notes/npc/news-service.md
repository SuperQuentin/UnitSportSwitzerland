# News service (`tools/NewsService`, #2347)

A net8 console worker (no ASP.NET, no NuGet package) that turns open data into the packs NPCs talk about. The contract it
shares with the game is `src/Npc/News/` (`NewsFact`, `FactChecker`, `NewsWriter`, `NewsPack`); sources and terms: `news-sources`.

- **Round:** each source has its own period (SLF 30 min, forecast 1 h, gusts 10 min, Basel 6 h, SIRI-SX 2 min). A parser is a pure
  static method (text and `now` in, facts out; `Intake` counts the unread items and logs their ids), so `NewsServiceTests` runs
  them on made-up fixtures in `tests/UnitSportSwitzerland.Tests/fixtures/news/`. A fact is published only if `NewsWriter.Written`
  passes `FactChecker`; otherwise the parser has a bug and it is logged as one. A snapshot source replaces all its facts on a
  good fetch; the others (gusts) merge by id. A failed fetch, or a document that cannot be read (`UnreadableException`, never an
  empty snapshot), keeps what there was and backs off (5 min doubling to 1 h; a 429/503 `Retry-After` is obeyed).
- **Words:** facts read `<Source> says <What> <Where> <When>.` in English, Swiss civil time (`CivilZone.Zurich`), absolute days
  ("on 15 December"), `InvariantCulture` everywhere. Police headlines in FR/DE/IT become a kind, a place in the feed's
  own canton, the day of the report and at most one unambiguous count of dead and injured: no name, age, nationality or address is
  ever kept. A person found again, a drill, a campaign or statistics is left unread. The police and SED feeds are off unless
  `NEWS_ALLOW` lists them; SIRI-SX is off without `NEWS_OTD_KEY` and was never run against the live feed (no key when written).
- **Places:** `PlaceFinder` reads `CountryData` (the embedded `switzerland.bin`): towns by name, nearest town, canton of a lat/lon,
  the place a headline names (capitalised, whole words, a name under four letters only after à, a, in or bei).
- **Lines:** with `NEWS_MODEL_URL` (an OpenAI-compatible server) new facts are asked of the model after the packs are written, within
  `NEWS_MODEL_SECONDS` a round; a line is kept by a hash of the fact's content, so only new facts cost a call. No URL: written lines.
  A model that does not answer ends the round and is asked again in the next one.
  Measured with Raon-1 nano on a GPU (Dec 15 2026, live SLF and MeteoSwiss facts): 0.7 s a line, 128 of 128 passed the checker at
  the first try. An earlier prompt got 129 of 140, 3 after the retry and 8 written, and said "The local says ...". Each fact is told how to
  open (`NewsWriter.Openings`), or every line starts with "Hey!". Some lines are still clumsy ("until the end of 17:00").
- **Output:** `NEWS_OUT` gets one pack per canton, `CH` for facts with no canton, and `index.json` last; a file is rewritten only when
  its content changed. `NEWS_DATA` (facts, lines, cached HTTP answers) is never public.
- **Run:** `dotnet run --project tools/NewsService -- --once` (settings are the `NEWS_*` variables listed at the top of `Program.cs`).
- **Deploy** (live since Dec 15 2026, no model, no key): `NEWS=1` in `tools/deploy.env` (with `TILES=1`), then `tools/deploy-linux.sh --news`. It deploys
  the worker alone: the running game server is not restarted, and `tools/deploy/add-news.sh` adds the one line each that an older
  `start-server.sh` and Caddyfile miss (old Caddyfile: `/etc/caddy/Caddyfile.before-news`). A full deploy includes it. It runs in the
  tmux session `unitsport-news`; log and settings (0600) in `news-service/`. Check: `https://<site>/news/index.json`. About 130 MB of RAM.
  `CH.json` is a 404 while no fact is country-wide.
- **In the game:** `NewsClient.Start()` (from `ClientWorld`) downloads `index.json` and the packs whose hash changed, every 30 min, from
  `--news-url` or the official site + `/news/`, checks each hash and keeps them in `user://news`, so the last packs work offline until
  their facts expire. No server, no news: it fails silently. `NewsClient.Book.For(canton, utcNow)` is what an NPC may say there and
  then. Check: `--newscheck`.
- **Known limits:** the checker compares details, not meaning: a low and a high swapped, or a wrong bare number equal to part of the
  date, pass. German names of French towns ("Sitten", "Genf") and "Brig" (the data has "Brig-Glis") are not found, so such a headline
  is left unread. An SLF region near a border is in both cantons' packs. No gust over 75 km/h and no Basel event was live when
  this was written: those two, SIRI-SX, SED and police are tested on fixtures only.
