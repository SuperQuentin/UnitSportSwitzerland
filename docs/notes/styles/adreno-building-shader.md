# A phone's building shader: the full one hung an Adreno 630 (#2159)

## What happened

On a Mi 8 (Adreno 630, stock driver: Vulkan 1.1.128, shader compiler EV031.32.02.01, built 09/2020) the game hung for
good about 4 s after `[world] on foot`, behind "Finding solid ground", once the buildings round the spawn came in.

- The driver cannot link the **Mobile ubershader of `cartoon_building.gdshader`** (`body/building.gdshaderinc`, the
  full finish): `I/AdrenoVK-0: Failed to link shaders. Info log: Assertion failed: false && "PSEUDOIMUL32 must not be
  seen here"`. Its compiler gives up lowering 32-bit multiplies past some size of a shader (other projects hit it on
  Adreno 610 too; no single line is the trigger). Godot then logs `Couldn't create Vulkan graphics pipelines (VkResult
  error -13)` and the buildings using it are not drawn.
- Godot compiles that pipeline on a `WorkerThreadPool` thread while the render loop waits for it
  (`PipelineHashMapRD::get_pipeline` → `wait_for_task_completion`, the ubershader is needed at once).
- Printing the error captures every script language's backtrace (`_err_print_error` →
  `ScriptServer::capture_script_backtraces` → `CSharpLanguage::debug_get_current_stack_info` →
  `DebuggingUtils_GetCurrentStackInfo`): the worker thread enters C#. When a garbage collection was stopping the world
  at that moment (the leaves streaming round the spawn allocate a lot), the worker waited in
  `mono_threads_attach_coop` → `mono_thread_info_attach`, the collection never finished and the main thread waited on
  the worker forever. Without a collection at that instant the three errors printed and the game went on (seen in a
  debug run).
- Found with lldb on a debug APK (the recipe in #2144's `core/mono-jit-phone`): the stuck worker's `_create_pipeline` frame held
  the `ShaderData` whose path read `res://shaders/cartoon_building.gdshader`; the engine frames were named by the error
  strings each function refers to (`llvm-objdump` of `libgodot_android.so`, adrp/add pairs into `.rodata`).

## The fix

- `StyleKit.Configure`: on a phone (`Platform.IsMobile`) a style's `<shader>_mobile.gdshader` replaces the shader when
  it exists (Very Low's `_standalone` variant still wins). `shaders/cartoon_building_mobile.gdshader` is the standalone
  headset's build of the building shader: `STANDALONE` (flat glass windows, no traced recess, room, shutters, sills or
  string courses) and `NO_DISCARD`. Measured on the Mi 8: the full build fails, `STANDALONE` alone (discard kept) still
  fails, `STANDALONE` + `NO_DISCARD` links (no `Failed to link`, in game and walking for minutes).
- **The cost on phones:** no discard on buildings, so the open-door leaves are not cut out of a doorway with a portal,
  and a building is not clipped by an interior's portal (`portal_clipped`); as on a Quest at Very Low. The 16-door loop
  of `open_door_leaf` and the portal test are what tip the build over the driver's limit; a cheaper discard for phones
  would win them back (not tried).
- PS1 and Realistic have no `_mobile` building variant: on such a driver they would fail the same way. A new
  heavy spatial shader should be tried on a phone, or given a `_mobile` variant.
- Still true in the engine: any Godot error on a worker thread enters C# for its backtrace, and on Mono that can hang
  if a collection is under way. Keep worker-thread errors away on phones; #2144's `[stall]` line
  does not see a hang (no next frame).
