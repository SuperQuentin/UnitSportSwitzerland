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
- **Remarks vs report (#2412):** each fact has a *report* (`NewsEntry.Line`/`Report`, the line above: source, time, every detail, full check) and
  three *remarks* (`NewsEntry.Remarks`): one or two casual sentences with no source, no clock time and no invented self (job, family, plans), so any
  NPC can say them. People do not recite the news; they remark on it, and give the report only when the player asks. The model writes each remark
  from `what` and `where` alone (`NewsWriter.RemarkPrompt`, one opening angle each, at `NEWS_REMARK_TEMP` 0.8, the report stays at 0.1), checked by
  `FactChecker.CheckRemark`: nothing is required but the subject (by kind) and a rough place (a whole word of the name); nothing may be invented or
  changed: a number the fact lacks or that lost its minus, a wrong "level", any clock time, a capitalised name inside a sentence that the fact lacks,
  or a word in `Shifts` the fact does not use (smaller: "low", "minor", "nothing to worry"; bigger: "huge", "very"; over: "ended", "lifted"; a day:
  "today", "tomorrow"). Each remark is tried twice, then replaced by `NewsWriter.Casual(fact, i)`, a written frame per kind of fact that
  passes the same check (a test runs it on every kind), never by the report; a remark that opens like another of the fact is also replaced.
  Not caught: a wrong place at the start of a sentence, a swapped low and high, meaning.
  Measured with Raon-1 nano on the live SLF and MeteoSwiss facts (Dec 16 2026, 221 facts, remarks at temperature 0.8; at 1.0 it invents
  "warm" and "mild", and with "leave the figures out" it recites more, so 0.8 and "do not read out its figures" stay): 1010 replies, 245 rejected
  (mostly "just", "still", "stays", "mild", "warm", "really", which shrink or add to the fact), 38 of 663 remarks written instead (22 facts, nearly
  all a low or moderate avalanche danger, where the model keeps saying "just low" or "still low"). Read by hand: true to the facts and shorter than the
  report, but still close to the fact's wording ("Well, Kerns will be between -1 and 6 degrees, and it'll stay dry"): the small model gives
  a rephrasing, not a personality. Variety between NPCs comes from the three openings, not from the content.
  The pack format number did not move: `remarks` is one more field that a game built before it ignores and that a pack made before it lacks
  (`NewsRemarkTests` reads each way). Game side: `entry.Remark(seed)` (a seed per NPC keeps its sentence; a pack without remarks gives a written
  one) and `entry.Report`. Who brings the news up, and the dialogue, are #2345.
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
