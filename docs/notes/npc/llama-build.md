# The llama-server we ship for Windows (#2377)

The game ships its own `llama-server.exe`, built from KRAFTON's llama.cpp fork (`github.com/krafton-ai/llama.cpp`, branch `raon-1-nano`, pinned to `b662635`). The fork was needed for Raon-1 nano, the first model; the shipped model is now Gemma 4 E4B (`model-eval`), which loads and runs in the fork. An upstream llama.cpp build would probably do for Gemma: not tried. `tools/build-llama.ps1` builds it with the **Vulkan** backend, with no CUDA toolkit and no Visual C++ redistributable on the player's side. The CUDA build for the Linux server and the evaluation stays the Docker image (`tools/npc-eval/docker`, `model-eval`).

## Build

`powershell -File tools/build-llama.ps1 [-Commit sha] [-BuildDir d] [-OutDir d] [-Clean] [-Jobs 8] [-Glslc exe] [-BuildShaderc]`

- Needs git and Visual Studio 2022 (C++ tools, its CMake and Ninja; found with `vswhere`) and a `glslc`. Nothing is installed: the Vulkan-Headers and SPIRV-Headers (`vulkan-sdk-1.4.363.0`) are shallow git checkouts, `vulkan-1.lib` is made from the exports of `System32\vulkan-1.dll` (`dumpbin` + `lib /def`). With `$VULKAN_SDK` set, its headers, lib and `glslc` are used instead.
- `glslc` is `-Glslc`, else `$GLSLC`, else the SDK's, else the Android NDK's (`%LOCALAPPDATA%\Android\Sdk\ndk\*\shader-tools`), else PATH; a candidate that does not run is skipped. `-BuildShaderc` builds shaderc `v2026.5` from source into the build folder (needs python; ~6 min) and uses that.
- Defaults: `BuildDir` = `test_output/llama/build`, but a path over 45 characters (any worktree) becomes `C:\ullama` (MAX_PATH); `OutDir` = `test_output/llama/windows`. Runs at below-normal priority. About 8 minutes the first time with 8 jobs, ~2 GB of disk.
- Options for players' PCs: `GGML_NATIVE=OFF` with AVX, AVX2, FMA, F16C, BMI2 on and AVX-512 off (any x86-64 from Haswell, 2013); `/MT` (`CMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded`, needs `CMP0091=NEW`); `GGML_OPENMP=OFF` (no `vcomp140.dll`; CPU-only speed with it off is not measured); `BUILD_SHARED_LIBS=OFF`; web UI, curl and OpenSSL off.
- The script fails (exit 1) on any step, and on any import that is not a Windows system DLL or `vulkan-1.dll` (it names `vcruntime`, `msvcp`, `vcomp`, `ucrtbase`, `api-ms-win-crt-*` as not system). It then runs `--list-devices` and fails if no Vulkan device shows.
- Missing `vulkan-1.dll` (checked through the game, not by this script): no Windows dialog; the exe ends at once (0xC0000135) and the game says `local: no usable GPU` (`model-connection`). Nothing to check beforehand.
- `-Clean` deletes `BuildDir` only if the script made it (a `.build-llama-marker` file written at creation), else it fails and names the folder. The text files shipped (`llama-server-build.txt`, licences) hold no absolute path: Visual Studio year, MSVC and SDK versions, the glslc version, and only the options whose value is not a path; the script fails if the builder's profile path occurs in any output file, the exe included (searched as ASCII and UTF-16).

## Package (`OutDir`, copied by `tools/release.sh` into `bin/llama/` of the Windows build when it exists, else a warning)

- `llama-server.exe` 39 MB (13 MB zipped), static, imports `KERNEL32 SHELL32 ADVAPI32 WS2_32 vulkan-1`.
- `LICENSE-llama.cpp.txt`: ggml/llama.cpp MIT, nlohmann/json, cpp-httplib, stb_image, miniaudio, subprocess.h, the vendored hash code, the Khronos Vulkan-Headers and SPIRV-Headers. `llama-server-build.txt`: repo, commit, options, tool versions, shader extension support, imports.
- The model's weights (Gemma 4 E4B, Apache-2.0) are not in the package: a player downloads them (`model-connection`).
- The `THIRD_PARTY_LICENSES.md` rows and the `Core/Licenses.cs` rows (Settings > About) are in. `LICENSE-llama.cpp.txt` holds the full texts, also Apache-2.0 and MIT for the Vulkan-Headers (its `LICENSE.md` only points at its `LICENSES/` folder).

## Vulkan or CUDA (RTX 2080 Ti, GPU 0 only, `-ngl 99 --ctx-size 16384 --parallel 4 --jinja`, Raon Q4_K_M, `eval.py --tests speed --lang english --thinking off`, 8 runs after a warm-up; p50 seconds)

| | CUDA (Docker) | Vulkan, NDK glslc (shipped) | Vulkan, shaderc (`-BuildShaderc`) |
|---|---|---|---|
| Turn alone / 3 at once / 9 at once, quiet PC | 1.0 / 2.1 / 3.9 | 1.0 / 2.8 / 6.8 | 1.2 / 3.1 / 9.4 |
| Same, PC busy (other builds, CPU 65-100 %) | 1.6-4.7 / 1.9-2.9 / 4.8-6.3 | 2.5 / 6.6 / 10.5 | 12.9 at 9 |
| First token alone: new prefix / cached prefix | 0.17 / 0.06 | 0.30 / 0.10 | 0.17 / 0.08 |
| Prompt tokens/s (1400-token prompt) | 3500-5800 | 2000-2200 | 3000-4100 |
| Decode tokens/s (one request, free text) | 60-170 | 115-190 | 90-150 |
| VRAM | 1.8 GB | 1.8 GB | 1.65 GB |
| Load (file cached) | 18-20 s (Docker) | 4-7 s | 3-4 s |
| First start, empty NVIDIA shader cache | none | first reply 26-34 s after launch | same |
| Package | ~745 MB zipped (estimate) | 13 MB | 18 MB |

- **Same replies**: all 110 replies of a run were valid JSON with three options on each backend, the same text for the same prompt.
- **CUDA** is ~1.5-2x faster at 3 and 9 requests at once and in prefill, and steadier when the PC is busy; **Vulkan** is as fast alone, loads faster, and ships as 13 MB against ~750 MB (CUDA would need `ggml-cuda.dll` 185 MB, `cublas64_12` 108 MB, `cublasLt64_12` 643 MB, `cudart` 0.5 MB, taken from LM Studio's files and zipped: an estimate, no Windows CUDA build was made).
- **Cards**: CUDA covers NVIDIA only, and only the architectures compiled in (Docker: sm 75, 86, 89 = Turing, Ampere, Ada; a GTX 10xx or an RTX 50xx needs more). Vulkan runs on NVIDIA, AMD and Intel (also integrated GPUs) with a Vulkan 1.2 driver; only the 2080 Ti was tried.
- The NDK `glslc` (shaderc 2022.3) lacks `GL_KHR_cooperative_matrix`, `GL_NV_cooperative_matrix2`, `GL_EXT_integer_dot_product`, `GL_EXT_bfloat16` and the fp4/fp8 types, so the device reports `int dot: 0 | matrix cores: none`. With shaderc 2026.5 it reports `bf16: 1 | int dot: 1 | matrix cores: NV_coopmat2`: prefill is 50-80 % faster, but 9 at once was not faster and the exe is 15 MB larger, so the shipped build keeps the NDK glslc. A 2080 Ti is the weakest case for those paths; a newer card may gain more (not measured).
- **First start**: the NVIDIA driver compiles every shader pipeline the first time a shape is used and caches it (`%LOCALAPPDATA%\NVIDIA\DXCache`, an 8 GB cache here). With an empty cache (`__GL_SHADER_DISK_CACHE_PATH=<empty dir>` per process, nothing of the user's is touched): ready after 12 s, first reply 16 s later (29 s after launch), then the first request at each new concurrency stalled 36-48 s (1, 3 and 9 requests at once), over 2 minutes in all. With a warm cache: ready 3-6 s, first reply 4 s after launch, no stalls. Not handled yet, left to [#2345](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2345) (the dialogue): a hidden warm-up (4 parallel requests of different lengths) behind a loading state, and "first start" said once; until then requests that time out meanwhile give the written lines.

## Traps met

- `ggml-vulkan` includes `<spirv/unified1/spirv.hpp>` from the system include path: the SPIRV-Headers install is added to `%INCLUDE%` (the SDK has it in its `Include`).
- A build folder reused after switching `glslc` fails at compile (`flash_attn_f32_f16_int8_data` undeclared): the generated shader header is stale. `-Clean`.
- `C:\msys64\mingw64\bin\glslc.exe` is a zero-filled file on this PC ("Exec format error" was this, not an architecture). The NDK one works.
- `--list-devices` does not print the `ggml_vulkan: N = <gpu> | uma: 0 | fp16 ... | matrix cores` lines (debug level, printed before `-v` is parsed): use `-lv 5` or `LLAMA_ARG_LOG_VERBOSITY=5`. `uma: 1` marks an integrated GPU.
- Vulkan device numbers are not `nvidia-smi` numbers: here `Vulkan1` is GPU 0 (no display) and `Vulkan0` the display GPU; check which GPU takes the memory. Pass `--device VulkanN` (the game's own start picks it: `LlamaDevices`, `model-connection`).
- Both backends slow down 2-4x when other processes use all CPU cores (a .NET build, the game itself): measure on a quiet PC, and expect Vulkan's 3 and 9 at once to suffer most.
