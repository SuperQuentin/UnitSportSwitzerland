// #2061: RoadGen in a Web Worker. Starts the .NET WebAssembly runtime (tools/RoadGenWasm, its _framework/ beside the page),
// builds the traffic-lights test region into the runtime's in-memory file system, times it and posts the JSON export back.
//   out first: { type: "ready" } (the page sends nothing before it)
//   in:  { cmd: "build", design?: string, blocks: number, verbose: boolean }: with `design` (a #2069 design document's JSON text, as
//        the editor will send) it is built in memory and its first `blocks` edits rebuilt; without, the test region through files
//   out: { type: "log", line } ... { type: "done", summary, json: ArrayBuffer, states: ArrayBuffer, startup: number } | { type: "error", message }

type Msg = { cmd: "build"; design?: string; blocks: number; verbose: boolean };

const post = (m: unknown, transfer: Transferable[] = []) => (self as unknown as Worker).postMessage(m, transfer);

let bench: any = null;
let startup = 0;
const t0 = performance.now();

// dotnet.js must be imported while this worker has no onmessage handler: it takes a worker that has one for a pthread of a
// threaded runtime and waits for a start message that never comes (.NET 9; without a handler it is the "sidecar", the runtime's
// own main thread in a worker). So: import first, then listen, then tell the page it may send.
const { dotnet } = await import(new URL("../_framework/dotnet.js", import.meta.url).href);

async function start(): Promise<any> {
  if (bench) return bench;
  const runtime = await dotnet.create();
  runtime.setModuleImports("roadgen", { log: (line: string) => post({ type: "log", line }) });
  const exports = await runtime.getAssemblyExports("RoadGenWasm");
  bench = exports.UnitSport.Tools.RoadGenWasm.Bench;
  startup = (performance.now() - t0) / 1000;
  post({ type: "log", line: `[worker] .NET runtime up in ${startup.toFixed(2)} s` });
  return bench;
}

self.onmessage = async (e: MessageEvent<Msg>) => {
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
