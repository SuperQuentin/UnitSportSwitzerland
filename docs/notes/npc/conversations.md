# Conversations with errand givers (#2345, part A)

Plan: `docs/plans/smart-npcs.md`. A giver's dialogue has a fourth choice, **Chat** (the third, before the farewell): the giver says a line,
asks a question, and the player picks one of three answers; six turns at most, the last one closes the talk. The text is written by a small
language model when there is one, and by hand-written lines when there is not. Nothing waits for the model.

Code: `src/Npc/Talk/` is plain C# (tier 0, `NpcTalkTests`); `src/Npc/Online/NpcTalk.cs` is its Godot half (RPCs, the world), `NpcTalkCheck` and
`NpcTalkNetProbe` the checks; the panel is `ErrandDialog`'s chat mode; the line over an NPC's head is `ChatBubbles.SaidByNpc`.

## A talk, turn by turn

| Turn | Model | Hand-written around it, and without a model |
|---|---|---|
| 0 | greets (or recalls the last talk) | the sheet's `Greeting` in front; a written beat |
| 1 | answers the player | a written reply and beat |
| 2 | with news: answers in one sentence, line only | the news remark follows, with its question and answers; else as turn 1 |
| 3 | after the remark: the checked line by code if asked for, else goes on to the second subject | the reaction of `TalkNews` in front |
| 4 | goes on; after the checked line it goes on to the second subject | the same reaction in front |
| 5 | answers and says goodbye in a few plain words, no time of day, line only | question and answers from the written closer, which is also the fallback |

A subject is held for three turns (0-2, 3-4); at a change the model is asked to answer first, then move on; while it stays, to add something it
has not said. A curious answer is put as a question to answer ("The visitor asks: ..."). After the news the visitor's answer is not quoted: the
written reaction has answered it. A word-overlap check against repeats was tried on a real run and left out: paraphrases share as few words as
good lines do.

**Line only** (turns 2 with news and 5): the request's schema is `TalkPrompt.LineSchema`, the message says so, there is no second request, and
`TalkValidator.ParseLine` holds the line to the same rules.

**Parts around a model's line** (`TalkEngine.Compose`, after the model's text passed every check): a prefix (greeting or news reaction), a
suffix (the news remark) and the question, answers and flags of a hand-written turn. The whole stays inside `TalkLimits`: only the leading
sentences of the model's part that fit are kept, and if none does the reply is refused. `TalkBy` stays the model's. `Partial` puts the
prefix in front of the streamed words.

**Why no model wrote a turn** is `TalkShown.Reason` ("no model", "late", "refused: ...", "news", "error", "" for a model's), in the
`[npc-talk] turn N ... by ...` log line. `--npc-talk-trace` adds one `published` line per turn with the text, the beat and the answer picked.

## The core (`src/Npc/Talk/`)

- `TalkTurn` `{line, question, options[3]}` and `TalkLimits` (line 240 chars / 45 words, question 140 / 25, option 80 / 16, a reply 2000 chars, 6 turns).
- `TalkValidator.Parse(json)` is strict and is the only door for text from a model, wherever it ran: JSON of depth 4, the three fields, plain
  Latin letters, digits and a few punctuation marks. Brackets, angle brackets, braces, backslashes, `|`, `@`, links, control, format and private-use
  characters, other scripts, emoji, runs of one punctuation mark, two options alike: the whole turn is refused. A trailing stage direction on an
  answer ("Just make it. (quickly)") is cut off; an answer that was only that is refused. `TalkQuality.Problem` then refuses generic questions
  ("how is your day"), a question inside the line, a repeated question, line or set of answers, and options that speak about "the player".
  `TalkNumbers` refuses a number (digits or number words; "one" alone is a pronoun) that was in none of the facts the model was shown: the NPC,
  the topic, what it remembers, what visitors answered.
- `TalkPrompt` (measured with Gemma 4 E4B, `model-eval`): the system message is the NPC in the second person and a few rules (speak about the
  one thing you are told, a line of your own with a small story or opinion, one question about it, plain everyday words, no place or person
  you were not told). Then a fixed worked example with an invented character. The **code picks what each turn is about** (job, hobby, goal,
  home, place). When the NPC remembers somebody, the first turn is about that instead: the last exchange, told as "Lea is back" when the same
  name walks up (`TalkHost.NameOf` of the session's lead) and as "a new visitor" who is told about Lea otherwise, both asking for a statement,
  not a question, that recalls it (asked only to "show you remember", E4B recalled in a question, which is dropped, or not at all). A greeting
  prepared for another player is remade on opening. The last answer's message carries the mood. The written lines do not recall. All of that
  is in the messages, never the system text, so the model server reuses its cache. English only, the language never named. The sampling is
  Gemma's (`TalkPrompt.Sampled`) and travels with the request to a player's PC.
- **Two requests a turn** (`TwoStepNpcModel`): the first writes `{line, question}` (streamed, so the panel writes it as it comes), the second the
  three answers (warm, curious, curt). E4B can write the tones back as the answers (seen once in 56 turns: "warm and friendly", ...): an
  answer that is only that (`TalkPrompt.IsEcho`, the tones' words defined beside the prompt) gets the options asked once more, and
  `TalkQuality` refuses it if it stays or comes from a player's PC. Between the two, `*` is
  removed and sentences ending in `?` are cut from the line when a statement of four words or more is left (the model's most common fault, and the
  validator still refuses the rest; a line that keeps its `?` skips the second request and is asked again). The streamed words may show the
  question before the final line replaces it. It runs **on the machine that has the model** (`NpcModelHost.Current` is wrapped): a player's PC still gets
  one ask a turn and sends back one `{line, question, options}`. Both fit in the request's one timeout (14 s).
- `TalkMemory` / `TalkMemoryBook`: what was said and chosen, the beats used, a mood from the answers; bounded (12 exchanges, 160 chars each, 48 beats,
  256 NPCs); dropped once nobody was within 400 m for 5 minutes. It belongs to the NPC, so a second player meets one that remembers. The news
  remark and the checked line are not remembered.
- `TalkWritten` + `assets/npc/talk.json`: ~66 hand-written beats (a line, a question, three answers, and a reply to each answer), picked by the
  sheet's topic, job, mood, trait, status, the kind of giver, the weather, the time of day, weighted by how many tags match, never the same beat or
  topic twice in a row. A 4-turn talk with no model never repeats (`AConversationOfFourTurnsWorksWithNoModelForEverySheet`, 300 sheets). Add beats
  there; `EveryWrittenBeatIsWellFormed` holds them to the validator's limits. **Standing in after a model's turn** (no beat to reply from), the
  reply does not pretend to answer, a beat about the model's subject is preferred (`TalkTurn.Subject`, `TalkWritten.About`), else a short
  sentence says that it changes.
- `TalkNews`: **news as small talk.** About 30 % of the NPCs (by seed) bring it up, on turn 2, only items whose canton or place fits (place 3,
  canton 2, country 1), never an expired one, never the same item in two NPCs within 250 m (`TalkClaims`). The remark is hand-written per kind
  of news, names subject and place and no figure or tense ("By the way, there is talk about the roads near Sierre."), with the options *Yes, a
  little* / *No. What is it about?* / *I would rather not hear it.* The checked full line of the news pack is said only for the second option,
  and only if the fact has not expired by then. **The model never reads the checked line**: it sees the remark as it was said (without a place
  that holds a figure, `TalkTurn.Told`) and, after the line, only that the NPC told what it knows and goes back to its subject.
- `TalkPlanner`: which greetings to prepare: within 50 m, standing (1.2 s) and not driving (6 m/s), the two nearest, at most 3 warm per player.
- `TalkAsks`: the server's asks to a player's PC, see below. `TalkWire`: the request as JSON, bounded on both ends.
- `TalkEngine`: everything above in one lock: sessions, who writes a turn, prefetch, first answer wins.

## Who writes the text, and the trust

Order: the talking player's own model (`local` or a URL in the settings), then the server's model, then the written lines. The server owns the
conversation: the turn number, the memory, the choice. Online only the server decides what is shown.

- A client with a model tells the server (`RequestModel`). The server sends it the request (`AskModel`, the same prompt a server model gets), the
  client runs its model and sends the text back (`Wrote`) as it is.
- **The text of a client is untrusted.** The server accepts it only from the peer it asked, for the conversation and the turn it asked it for,
  once, before it expires (16 s), under a token bucket (burst 8, 1.5/s); five strikes in 10 s and that peer is not asked for a minute
  (`TalkAsks`; a late reply to an ask the server itself cancelled, an unused prepared one, is dropped without a strike). Then `TalkValidator`,
  `TalkQuality` and `TalkNumbers`, a second attempt, and a bad text is a strike (`PeerRefused`) and the next source. A muted player's model (chat's mutes, `ChatManager.IsMutedNow`) is not asked at all. The UI never interprets text: the panel and
  the bubble draw plain letters, and the client runs `TalkValidator.Clean` on what the server sends anyway.
- The line is sent to the players in the conversation (`Turn`) and to those within 40 m who are not in it (`Said`, a bubble over the NPC's head);
  a receiver who has the writer on the chat's ignore list drops it.
- A model that answers "unavailable" is left alone for 20 s (the written lines speak). A turn that has not come after 6 s (`TalkHost.DefaultPatience`,
  `--npc-talk-patience`) is the written one, and the request is cancelled.
- Offline the client plays the server's part with the same engine: its model is "the server's"; `TalkEngine.Partial` streams the line so the
  panel writes it as it comes.

## No waiting

- A greeting is prepared when a player stands within 50 m of a giver (`TalkPlanner`, `NpcTalk` samples once a second): the first request after
  that is a hit. The model is only asked when there is one: with none, nothing is prepared (the written line costs nothing).
- While the player reads, the replies to all three answers are asked at once (`MaxParallel` 3 at a time on a small model); the two unused are
  cancelled when one is chosen, which frees the model server's slots.
- The panel shows "Hmm." until the first line is there, writes the line word by word (18 words/s; the answers open when it is all there), and a
  turn the model has not made in 6 s is the written one (measured, below).
- The prefix is shared: see `TalkPrompt`.
- `NpcModelHost.Offered` is off until the conversations are better (#2649). `WarmedModel` (both the server's and a `local` player's model) warms the model up at start: hidden requests of 4
  and 40 words, then four at once, since a first start loads for tens of seconds and stalls at each new number of parallel requests
  (`npc/llama-build`). **Until that is done the model counts as not there**, so the written line is shown at once instead of after the patience;
  the same with no model, offline without one, and on a server without one. A change of the model setting drops the greetings the old one prepared.
- A player's PC is not told that the server cancelled a prepared reply (there is no RPC for it): it finishes generating it for nothing.

## The server needs the news and a model

The dedicated server reads the news only with `--news-url <base>` (`NewsClient` is quiet on a headless server otherwise): without it no NPC
brings up the news. Its model is `server` = a llama-server on `127.0.0.1:8080` (`HttpNpcModel`): without one the server's NPCs speak written lines
and any client with a model of its own still writes its own. Deploy scripts were not changed by #2345.

## Bots and the other devices

`NpcTalk.Open(actor, npcId)` and `NpcTalk.Answer(actor, npcId, choice)` are the server methods; the RPC and a bot call the same ones, and
`NpcTalk.TurnFor(peer)` is a bot's sense. Row in `bots/bot-capability-map`. Keys: 1-3 answer, 0 / Esc / B back to the errands, C (or 3) opens
Chat; the pad's D-pad and A; touch and VR through the same panel's buttons (row in `xr/vr-action-map`).

## Checks

- Tier 0 `NpcTalkTests` (validator against hostile text, wire, prompt, memory, written talk, news rules, planner, asks, the engine with a fake model).
- Quick `--npctalkcheck --npc-fake-model` (`src/Npc/Online/NpcTalkCheck.cs`): the panel, the prepared greeting, word by word, key 1, memory, B, the
  bubble, a hostile model, no model. `FakeNpcModel` is the model that is not one (`--npc-fake-model [hostile]`).
- Net `tools/npctalknetcheck.sh`: server with no model, Lea with a fake one, Tom with none: the same line on both, a client-made line relayed, the
  first answer counts and the late one is refused, a bad text refused by the server, written lines alone to the end. It cannot make two answers
  land in the same millisecond: the tie is the unit test's (`FirstAnswerWinsAndLateOrWrongTurnAnswersAreRefused`).
- Real model (`NpcTalkRealModelTests`, off unless `UNITSPORT_NPC_REAL=1`, `UNITSPORT_NPC_LLAMA`, `UNITSPORT_NPC_MODEL_FILE`; also
  `UNITSPORT_NPC_PATIENCE`, `_GPU` (nvidia-smi index), `_ROUND`, `_ONLY`): 14 givers of other kinds, cantons, weather and hours, whole talks to
  the goodbye, five with made-up news (all three answers to the remark), four visited twice (two after the checked line was said, one under
  another name), through the shipped path (`WarmedModel` over `TwoStepNpcModel` over `local`). Writes `test_output/npc-talk/<round>.txt`,
  `.json`, `-metrics.json` (rejected turns with reasons, turns by reason, requests that held a checked line, reply and wait percentiles),
  `-raw.jsonl` (every request and reply). **Two cards at once**: one `TESTS_QUEUE=0 dotnet test --no-build` per card, each with its own `_ONLY` and `_ROUND`
  and `GGML_VK_VISIBLE_DEVICES=0` or `1` (the llama-server inherits it; without it both can pick the same card). Each takes its own free port.

  Last run of the four-turn harness before the flow above (Dec 23 2026, E4B on one RTX 2080 Ti, patience 6 s): 2 of 181 asks rejected, 0 of 56
  turns written, reply p50 / p90 3.1 / 4.2 s, player wait p50 / p90 1.9 / 3.5 s. A second run beside the game's net checks (CPU 97-100 %):
  10 of 56 turns written, all because late. So a busy PC, not the text, is what costs written turns.

## Not here

NPC-to-NPC chatter and the pedestrians (part B), voices (#2416), real incidents (#2348).
