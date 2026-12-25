// #2061: RoadGen in a Web Worker. Starts the .NET WebAssembly runtime (tools/RoadGenWasm, its _framework/ beside the page),
// builds the traffic-lights test region into the runtime's in-memory file system, times it and posts the JSON export back.
//   out first: { type: "ready" } (the page sends nothing before it)
//   in:  { cmd: "build", design?: string, blocks: number, verbose: boolean }: with `design` (a #2069 design document's JSON text, as
//        the editor will send) it is built in memory and its first `blocks` edits rebuilt; without, the test region through files
//   out: { type: "log", line } ... { type: "done", summary, json: ArrayBuffer, states: ArrayBuffer, startup: number } | { type: "error", message }
// The editor (#2086, src/editor/build.ts):
//   in:  { cmd: "validate", id, design }            out: { type: "checked", id, errors: string (a JSON array of DesignErrors) }
//   in:  { cmd: "design", id, design, reset? }      out: { type: "built", id, result: string (JSON), json?: ArrayBuffer } | { type: "error", id, message }
//        `design` checked and built from the last build (RoadGenWasm's BuildDesign: #2077's rebuild of the edit's context);
//        and while it runs { type: "progress", id, stage, done } (#2760: RoadGen's BuildProgress, done 0 to 1)
//        `reset` builds it whole; `json` is left out when the build changed nothing (result.mode "same")
//   in:  { cmd: "preview", id, design }            out: { type: "previewed", id, result: string (JSON), json?: ArrayBuffer }
//        #2150: the edit's preview from the last build (RoadGenWasm's PreviewDesign: its changed roads and a street round them,
//        inexact; the last build kept), `json` its export when result.mode is "preview"
// The OSM import (#2090, src/import/osm-dialog.ts):
//   in:  { cmd: "importOsm", id, osm, options }   out: { type: "imported", id, result: string (RoadGenWasm's ImportOsm JSON) }

type Msg = { cmd: "build"; design?: string; blocks: number; verbose: boolean }
  | { cmd: "validate"; id: number; design: string }
  | { cmd: "design"; id: number; design: string; reset?: boolean }
  | { cmd: "preview"; id: number; design: string }
  | { cmd: "importOsm"; id: number; osm: string; options: string };

import { frameworkMode, loadFramework } from "./framework-fetch.ts";

const post = (m: unknown, transfer: Transferable[] = []) => (self as unknown as Worker).postMessage(m, transfer);

let bench: any = null;
/** The design being built: its progress is posted under its id (the build is one synchronous call, a post leaves at once). */
let building = 0;
let startup = 0;
const t0 = performance.now();

// dotnet.js must be imported while this worker has no onmessage handler: it takes a worker that has one for a pthread of a
// threaded runtime and waits for a start message that never comes (.NET 9; without a handler it is the "sidecar", the runtime's
// own main thread in a worker). So: import first, then listen, then tell the page it may send.
const { dotnet } = await import(new URL("../_framework/dotnet.js", import.meta.url).href);

// one start, shared: the editor posts a check and a build at once, and a second dotnet.create() fails ("already loaded")
let starting: Promise<any> | null = null;
function start(): Promise<any> {
  return starting ??= (async () => {
    // #2095: _framework's .wasm precompressed on hosts that do not compress them (framework-fetch.ts)
    const runtime = await dotnet.withResourceLoader(loadFramework).create();
    runtime.setModuleImports("roadgen", {
      log: (line: string) => post({ type: "log", line }),
      progress: (stage: string, done: number) => post({ type: "progress", id: building, stage, done }),
    });
    const exports = await runtime.getAssemblyExports("RoadGenWasm");
    bench = exports.UnitSport.Tools.RoadGenWasm.Bench;
    startup = (performance.now() - t0) / 1000;
    post({ type: "log", line: `[worker] .NET runtime up in ${startup.toFixed(2)} s (framework: ${await frameworkMode() ?? "default"})` });
    return bench;
  })();
}

self.onmessage = async (e: MessageEvent<Msg>) => {
  const m = e.data;
  if (m.cmd === "importOsm") {
    try { post({ type: "imported", id: m.id, result: (await start()).ImportOsm(m.osm, m.options) }); }
    catch (err) { post({ type: "error", id: m.id, message: String((err as Error)?.stack ?? err) }); }
    return;
  }
  if (m.cmd === "preview") {
    try {
      const b = await start();
      const result: string = b.PreviewDesign(m.design);
      if (JSON.parse(result).mode !== "preview") { post({ type: "previewed", id: m.id, result }); return; }
      const json = (b.PreviewJson() as Uint8Array).slice().buffer;
      post({ type: "previewed", id: m.id, result, json }, [json]);
    } catch (err) {
      // a preview that fails is skipped: the exact build comes next all the same
      post({ type: "previewed", id: m.id, result: JSON.stringify({ ok: false, mode: "none", message: String((err as Error)?.message ?? err) }) });
    }
    return;
  }
  if (m.cmd === "validate" || m.cmd === "design") {
    try {
      const b = await start();
      if (m.cmd === "validate") { post({ type: "checked", id: m.id, errors: b.Validate(m.design) }); return; }
      if (m.reset) b.Reset();
      building = m.id;
      const result: string = b.BuildDesign(m.design);
      const r = JSON.parse(result);
      // nothing changed (an edit RoadGen reads the same): no export to hand over again
      if (!r.ok || r.mode === "same") { post({ type: "built", id: m.id, result }); return; }
      const json = (b.Json() as Uint8Array).slice().buffer;
      post({ type: "built", id: m.id, result, json }, [json]);
    } catch (err) {
      post({ type: "error", id: m.id, message: String((err as Error)?.stack ?? err) });
    }
    return;
  }
  try {
    if (e.data.cmd !== "build") return;
    const b = await start();
    const summary: string = e.data.design !== undefined
      ? b.RunDesign(e.data.design, e.data.blocks, e.data.verbose)
      : b.Run("/bench", e.data.blocks, e.data.verbose);
    const json: Uint8Array = b.Json();
    const states: Uint8Array = b.States();
    // copies out of the runtime's heap, handed over without another copy
    const jb = json.slice().buffer, sb = states.slice().buffer;
    post({ type: "done", summary, json: jb, states: sb, startup }, [jb, sb]);
  } catch (err) {
    post({ type: "error", message: String((err as Error)?.stack ?? err) });
  }
};
post({ type: "ready" });
