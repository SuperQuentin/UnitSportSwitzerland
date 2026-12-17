# Conversations with errand givers (#2345, part A)

Plan: `docs/plans/smart-npcs.md`. A giver's dialogue has a fourth choice, **Chat** (the third, before the farewell): the giver says a line,
asks a question, and the player picks one of three answers; six turns at most, the last one closes the talk. The text is written by a small
language model when there is one, and by hand-written lines when there is not. Nothing waits for the model.

Code: `src/Npc/Talk/` is plain C# (tier 0, `NpcTalkTests`); `src/Npc/Online/NpcTalk.cs` is its Godot half (RPCs, the world), `NpcTalkCheck` and
`NpcTalkNetProbe` the checks; the panel is `ErrandDialog`'s chat mode; the line over an NPC's head is `ChatBubbles.SaidByNpc`.

## The core (`src/Npc/Talk/`)

- `TalkTurn` `{line, question, options[3]}` and `TalkLimits` (line 240 chars / 45 words, question 140 / 25, option 80 / 16, a reply 2000 chars, 6 turns).
- `TalkValidator.Parse(json)` is strict and is the only door for text from a model, wherever it ran: JSON of depth 4, the three fields, plain
  Latin letters, digits and a few punctuation marks. Brackets, angle brackets, braces, backslashes, `|`, `@`, links, control, format and private-use
  characters, other scripts, emoji, runs of one punctuation mark, two options alike: the whole turn is refused. `TalkQuality.Problem` then refuses
  generic questions ("how is your day"), a question already asked of this NPC, and options that speak about "the player".
- `TalkPrompt`: the system message is the sheet, the place and the day, then the rules, **the same for every turn of every NPC of the same sheet**, so
  a model server reuses its cache. Rules: English only and the language is never named; no hello (the sheet's `Greeting` is put in front in code);
  the question is about the same subject as the line, never small talk; the options are in the visitor's own voice and are three attitudes (warm,
  curious, blunt); the three prepared replies differ only in their last message ("The visitor answered: ... (friendly|curious|curt)").
- `TalkMemory` / `TalkMemoryBook`: what was said and chosen, the beats used, a mood from the answers; bounded (12 exchanges, 160 chars each, 48 beats,
  256 NPCs); dropped once nobody was within 400 m for 5 minutes. It belongs to the NPC, so a second player meets one that remembers.
- `TalkWritten` + `assets/npc/talk.json`: ~66 hand-written beats (a line, a question, three answers, and a reply to each answer), picked by the
  sheet's topic, job, mood, trait, status, the kind of giver, the weather, the time of day, weighted by how many tags match, never the same beat or
  topic twice in a row. A 4-turn talk with no model never repeats (`AConversationOfFourTurnsWorksWithNoModelForEverySheet`, 300 sheets). Add beats
  there; `EveryWrittenBeatIsWellFormed` holds them to the validator's limits.
- `TalkNews`: **news as small talk.** About 30 % of the NPCs (by seed) bring it up, only items whose canton or place fits (place 3, canton 2,
  country 1), never an expired one, never the same item in two NPCs within 250 m (`TalkClaims`). Turn 1 is a hand-written lead-in per kind of news
  that names subject and place and no figure or tense ("People are talking about something on the road near Sierre."), with the options *Yes, a
  little* / *No. What is it about?* / *I would rather not hear it.* The checked full line of the news pack is said only for the second option, and
  only if the fact has not expired by then. **The model is never asked to state news**: news turns are left out of the history it sees.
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
  (`TalkAsks`). Then `TalkValidator` and `TalkQuality`, a second attempt with a looser request, and a bad text is a strike (`PeerRefused`) and
  the next source. A muted player's model (chat's mutes, `ChatManager.IsMutedNow`) is not asked at all. The UI never interprets text: the panel and
  the bubble draw plain letters, and the client runs `TalkValidator.Clean` on what the server sends anyway.
- The line is sent to the players in the conversation (`Turn`) and to those within 40 m who are not in it (`Said`, a bubble over the NPC's head);
  a receiver who has the writer on the chat's ignore list drops it.
- A model that answers "unavailable" is left alone for 20 s (the written lines speak). A turn that has not come after 3.5 s is the written one,
  and the request is cancelled.
- Offline the client plays the server's part with the same engine: its model is "the server's"; `TalkEngine.Partial` streams the line so the
  panel writes it as it comes.

## No waiting

- A greeting is prepared when a player stands within 50 m of a giver (`TalkPlanner`, `NpcTalk` samples once a second): the first request after
  that is a hit. The model is only asked when there is one: with none, nothing is prepared (the written line costs nothing).
- While the player reads, the replies to all three answers are asked at once (`MaxParallel` 3 at a time on a small model); the two unused are
  cancelled when one is chosen, which frees the model server's slots.
- The panel shows "Hmm." until the first line is there, writes the line word by word (18 words/s; the answers open when it is all there), and a
  turn the model has not made in 3.5 s is the written one.
- The prefix is shared: see `TalkPrompt`.
- `NpcModelHost.Offered` is on. When the setting is `local` (and on a dedicated server) `NpcTalk` warms the model up with two hidden requests
  (4 and 40 words) at start, since a first start can stall 26-48 s (`npc/llama-build`); written lines speak meanwhile and a player without the model
  sees no error. A change of the model setting drops the greetings the old one prepared.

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
- Real model (`NpcTalkRealModelTests`, off unless `UNITSPORT_NPC_REAL=1`, `UNITSPORT_NPC_LLAMA`, `UNITSPORT_NPC_MODEL_FILE`; 14 givers of other kinds,
  cantons, weather and hours, four turns each; output `test_output/npc-talk/<UNITSPORT_NPC_ROUND>.txt`, `.json`, `-raw.jsonl`). Raon-1-nano Q4_K_M on an
  RTX 2080 Ti shared with other work: a request takes about 1.3-2.1 s (median), a greeting nobody prepared is shown after 1.3-2.1 s, a prepared one at once,
  a reply prepared while reading at once. What it got wrong, and what the engine does about it: it asked "What brings you here" whatever the
  prompt said (the prompt had quoted it: quoting a bad example teaches it), put its question in the line, repeated a question, a line or the same three
  answers, and asked the visitor about the giver's own goal. `TalkQuality` refuses those (the retry, then the written turn), and the prefetch compares
  against the turn on show too. It still names its mood now and then ("I'm annoyed by that") and its answers are often questions to the giver
  rather than statements of the visitor: a bigger model would be better, nothing else is known to fix it.

## Not here

NPC-to-NPC chatter and the pedestrians (part B), voices (#2416), real incidents (#2348).
