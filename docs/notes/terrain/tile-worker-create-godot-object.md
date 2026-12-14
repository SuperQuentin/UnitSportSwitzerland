# A tile worker must not create a Godot object after the engine starts tearing down

- **A tile worker must not create a Godot object after the engine starts tearing down.** Workers
  make `ArrayMesh`/`MultiMesh` themselves, and one that did so during quit was `Fatal error.
  0xC0000005` in `ArrayMesh..ctor` — the process died on exit. It only showed once something was
  always building at quit, which a generated world is (3 of 3 fly probes crashed).
  `ChunkManager._ExitTree` cancels every build and waits up to 3 s for `_buildsInFlight` to reach
  0, and every worker checks its token right before each Godot call; either alone leaves a race.
  Related: `ClientTerrainSync` continues on the thread pool, so anything it raises that touches UI
  or nodes must be marshalled (`Status` is deferred; the merge runs via `OnMainThread`).
- **On a headless run the workers and the main thread take turns in the mesh store (#2274).** Godot's
  dummy renderer (`--headless`) keeps meshes in a store that is not thread-safe: `RID_Owner<DummyMesh>`, where the
  real renderer's is `RID_Owner<Mesh, true>`. Every `Label3D` and `BoxMesh` the main thread makes allocates a mesh
  in it. London's leaves commit hundreds of street names while the workers build the next leaves' `ArrayMesh`es,
  and the store came apart: "Initializing already initialized RID", then `0xC0000005` in `Label3D..ctor`.
  `Core.RenderGate` fixes it. On a headless run the main thread holds the gate except for a window each frame,
  and a worker takes it around each mesh it makes or frees. The `ChunkNode` helpers take it, so a new worker-side
  mesh goes through them or takes `RenderGate.Hold()` itself. A windowed run never takes the gate.
