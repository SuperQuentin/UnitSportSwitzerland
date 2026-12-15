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
| `local` | A `llama-server` this game starts: `npcLlamaServer` (the program; empty = the copy shipped in `bin/llama/`, found as `BundledTools` finds its tools, never on PATH) and `npcModelFile` (the .gguf; how it reaches players is undecided, nothing downloads it). One of them missing: none. `--npc-llama-server` and `--npc-model-file` set them for one run |
| `http(s)://...` | That server, for tests; `/v1` is added to a bare host. `npcModelName` names the model for Ollama and vLLM |
| `off` | None. Test runs are always on it (`GameSettings.TestProfile`) |

The model's port stays on the server's own machine: never open it to players. The Linux server has no GPU (Dec 15 2026): expect 5 s or more a turn there, one at a time (`model-eval`, CPU column).

## `local`

Started by the first request on a free port of `127.0.0.1` (tested: `Arguments` holds `--host 127.0.0.1`), 4 slots of 4096 tokens, stopped with the game (`Main._ExitTree`). KRAFTON's fork, Windows build with the Vulkan backend (`llama-build`). While it loads, requests time out and the written lines speak; a program that stops, a missing GPU or a load past 3 minutes is not retried that session. Each of start, ready (device, seconds to load) and cannot-run is one `[npc] local: ...` line through the log callback (`GD.Print`, a warning for a failure); `LocalNpcModel` itself stays plain C#.

- **One GPU, chosen first** (`LlamaDevices`): `<program> --list-devices` (20 s limit) prints `Available devices:` then `  Vulkan0: <name> (<total> MiB, <free> MiB free)` on stdout, CPU entries left out by the program itself. The device with most free memory that has room for the file + 1 GiB (`HeadroomMiB`, not measured yet) gets `--device <name> --split-mode none`: without it llama.cpp splits a model over every GPU, and with no GPU it runs on the CPU (5 s or more a turn). None: `local: no usable GPU`. **Integrated GPUs cannot be told apart in that output** (the Vulkan type is not printed). The fork lists only discrete and integrated GPUs, never llvmpipe (type CPU), unless nothing else exists, in which case a non-CPU one is taken; an integrated GPU's "memory" is all the shared heaps, so on a PC with a small discrete card a large iGPU can win by free memory. No name list: not handled.
- **Crash:** on Windows the program lives in a job object (`JobProcess`, `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`, one non-inheritable handle kept for the process's life), so Windows ends it whenever the game ends, killed hard included. No job, or no way to put the program in it: it is killed and the reason is `local: ...`. Normal exit still goes through `Dispose`. Other systems: unchanged, a game that crashes leaves its llama-server running. The process is assigned right after it starts (not created suspended); the server starts no children of its own.
- **Missing `vulkan-1.dll`:** no Windows dialog. A copy of an exe with an import name patched, started by .NET (`Process.Start`) and by the game, ends at once (0xC0000135) and the game says `local: no usable GPU`; nothing to set.
- **Check:** `--npc-model-check [hold]` asks `NpcModelHost.Current` one turn built from a drawn sheet with the turn schema; settings only from the command line (a test run never reads settings.json). `tools/npc-local-check.sh [--server exe] [--model gguf]` (Git Bash, needs the model, not in a tier) runs: reply, address 127.0.0.1 only (`Get-NetTCPConnection` by the server's PID), game killed with `taskkill /F` on its PID only, normal exit, model missing, program missing, a program with a missing DLL; all by PID.

## Measured with the real model (Dec 15 2026, RTX 2080 Ti, the Docker image, 4 slots)

- 30 drawn characters, one turn each: 30 replies in the right shape, first word after 0.2-2.3 s. The whole turn took 0.8-2.9 s for the first ten and 3-9 s for the rest, with other sessions working on the same machine; `model-eval` has the clean timings.
- One reply of the 30 was valid JSON with `</tool_call></think>` inside an answer: hence the check on the template's words. A `maxLength` on the strings of step 3's schema would cut such a reply sooner.
- A timeout of 0.2 s and a cancel at 0.3 s both came back on time.
- `local` through the real game (Dec 15 2026, Windows build, Vulkan, 2 x RTX 2080 Ti, Q4_K_M): `--list-devices` 0.6 s; Vulkan1 chosen (10470 MiB free of 11241); first ever run 29 s to load and 83 s to the first valid turn (cold disk and shader cache), the next 4.8 s to load and 7.4 s in all (device list, load and the turn). All six cases of `npc-local-check.sh` pass. Tier 0 covers the device parsing, the arguments, the job object and the missing paths.
