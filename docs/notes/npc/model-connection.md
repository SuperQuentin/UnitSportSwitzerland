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

- **One GPU, chosen first** (`LlamaDevices`): `<program> --list-devices` (20 s limit) prints `Available devices:` then `  Vulkan0: <name> (<total> MiB, <free> MiB free)` on stdout, CPU entries left out by the program itself. The device with most free memory that has room for the file + 768 MiB (`HeadroomMiB`, measured below) gets `--device <name> --split-mode none`: without it llama.cpp splits a model over every GPU, and with no GPU it runs on the CPU (5 s or more a turn). None: `local: no usable GPU`. **Integrated GPUs cannot be told apart in llama.cpp's output** (the Vulkan type is not printed) and an integrated GPU's "memory" is all the shared heaps, so it would win by size. The game's own adapter decides instead (`NpcModelHost.Adapter()`, `RenderingServer.GetVideoAdapterName/Type()`, `LlamaDevices.Allowed`): a discrete adapter allows only the devices of its name (case-insensitive, either name containing the other: OpenGL appends "/PCIe/SSE2"; identical cards: most free memory), so a small discrete card with no room gives the written lines, never the integrated GPU's memory; an integrated adapter's name is excluded; unknown or no name (headless) allows all. A discrete adapter matching no listed device: `local: no listed GPU is the game's discrete adapter <name>`. The fork lists only discrete and integrated GPUs, never llvmpipe (type CPU), unless nothing else exists. What Godot 4.7.2 returns here (RTX 2080 Ti, windowed): Forward+/mobile on D3D12 `DiscreteGpu`; the OpenGL compatibility renderer `Other` (so unknown); headless (dummy renderer) `Other` and an empty name. Not seen: an integrated adapter.
- **Crash:** on Windows the program lives in a job object (`JobProcess`, `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`, one non-inheritable handle kept for the process's life), so Windows ends it whenever the game ends, killed hard included. No job, or no way to put the program in it: it is killed and the reason is `local: ...`. Normal exit still goes through `Dispose`. Other systems: unchanged, a game that crashes leaves its llama-server running. The process is assigned right after it starts (not created suspended); the server starts no children of its own.
- **Missing `vulkan-1.dll`:** no Windows dialog. A copy of an exe with an import name patched, started by .NET (`Process.Start`) and by the game, ends at once (0xC0000135) and the game says `local: no usable GPU`; nothing to set.
- **First start (open, #2345):** with an empty shader cache the first requests stall 36-48 s at each new number of parallel requests (`llama-build`); nothing warms the model up yet, so requests time out into written lines meanwhile. A hidden warm-up is for [#2345](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2345).
- **Check:** `--npc-model-check [hold]` asks `NpcModelHost.Current` one turn built from a drawn sheet with the turn schema; settings only from the command line (a test run never reads settings.json). `tools/npc-local-check.sh [--server exe] [--model gguf]` (Git Bash, needs the model, not in a tier) runs: reply, address 127.0.0.1 only (`Get-NetTCPConnection` by the server's PID), game killed with `taskkill /F` on its PID only, normal exit, model missing, program missing, a program with a missing DLL; all by PID.

## Measured with the real model (Dec 15 2026, RTX 2080 Ti, the Docker image, 4 slots)

- 30 drawn characters, one turn each: 30 replies in the right shape, first word after 0.2-2.3 s. The whole turn took 0.8-2.9 s for the first ten and 3-9 s for the rest, with other sessions working on the same machine; `model-eval` has the clean timings.
- One reply of the 30 was valid JSON with `</tool_call></think>` inside an answer: hence the check on the template's words. A `maxLength` on the strings of step 3's schema would cut such a reply sooner.
- A timeout of 0.2 s and a cancel at 0.3 s both came back on time.
- `local` through the real game (Dec 15 2026, Windows build, Vulkan, 2 x RTX 2080 Ti, Q4_K_M): `--list-devices` 0.6 s; Vulkan1 chosen (10470 MiB free of 11241); first ever run 29 s to load and 83 s to the first valid turn (cold disk and shader cache), the next 4.8 s to load and 7.4 s in all (device list, load and the turn). All six cases of `npc-local-check.sh` pass (headless runs; the choice also made in windowed runs on Forward+/mobile and OpenGL).
- VRAM of the server with 4 slots x 4096 (`-c 16384`, `--parallel 4`), model file 1986 MiB, per-GPU `nvidia-smi` delta on a quiet GPU: +1557 MiB when loaded, +2391 MiB after two rounds of 4 concurrent 3000-token requests (so 405 MiB beyond the file); the desktop's own ±50 MiB is in it. Hence `HeadroomMiB` 768. Another llama-server of someone else ran on the other GPU meanwhile. Tier 0 covers the device parsing, the arguments, the job object and the missing paths.
