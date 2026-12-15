# The connection to a language model (#2344)

Code: `src/Npc/Model/` (plain C#, tier 0: `NpcModelTests`, against a small server of the test's own). The game's side is `NpcModelHost.Current`. Nothing asks it yet: the dialogue is #2345.

## Asking

`INpcModel.Ask(NpcRequest, onText, cancel)` never throws for a model that is missing, slow or wrong. The reply is `Ok`, `Unavailable`, `TimedOut`, `Cancelled` or `BadReply`; anything but `Ok` means the written lines speak. `onText` gets the words as they stream, on a worker thread, before the reply is known to be valid. `Available` false: do not build the prompt.

`HttpNpcModel` speaks the OpenAI chat API (llama.cpp, Ollama, vLLM): streamed, `response_format` with the JSON schema, `cache_prompt`, thinking off (`chat_template_kwargs`), temperature 0.1 and presence penalty 1.5 (`model-eval`). Redirects are refused. A reply that is cut, broken off, no JSON where a schema was asked, or that holds the chat template's own words is `BadReply`.

## The setting

`npcModel` in `settings.json`, or `--npc-model <v>` for one run. There is no row in the settings menu until something talks (#2345).

| Value | What answers |
|---|---|
| `server` (default) | The dedicated server asks the llama-server beside it, `http://127.0.0.1:8080/v1`. A client has no model of its own: the game server will send it the lines. Offline: none |
| `local` | A `llama-server` this game starts: `npcLlamaServer` (the program) and `npcModelFile` (the .gguf). One of them missing: none |
| `http(s)://...` | That server, for tests; `/v1` is added to a bare host. `npcModelName` names the model for Ollama and vLLM |
| `off` | None. Test runs are always on it (`GameSettings.TestProfile`) |

The model's port stays on the server's own machine: never open it to players. The Linux server has no GPU (Dec 15 2026): expect 5 s or more a turn there, one at a time (`model-eval`, CPU column).

## `local`

**The game ships no llama-server yet.** Raon-1 nano needs KRAFTON's fork (`model-eval`), and the owner decided to build it for Windows and ship it (Dec 15 2026): not done yet. Started by the first request on a free port of `127.0.0.1`, 4 slots of 4096 tokens, stopped with the game (`Main._ExitTree`). While it loads, requests time out and the written lines speak; a program that stops is not started again that session. Not handled: a game that crashes leaves its llama-server running (a Windows job object would end it).

## Measured with the real model (Dec 15 2026, RTX 2080 Ti, the Docker image, 4 slots)

- 30 drawn characters, one turn each: 30 replies in the right shape, first word after 0.2-2.3 s. The whole turn took 0.8-2.9 s for the first ten and 3-9 s for the rest, with other sessions working on the same machine; `model-eval` has the clean timings.
- One reply of the 30 was valid JSON with `</tool_call></think>` inside an answer: hence the check on the template's words. A `maxLength` on the strings of step 3's schema would cut such a reply sooner.
- A timeout of 0.2 s and a cancel at 0.3 s both came back on time.
- `local` was never run with a real llama-server: there is none for Windows. Tier 0 covers the missing paths and a program that stops at once.
