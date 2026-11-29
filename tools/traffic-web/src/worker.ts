// #2061: RoadGen in a Web Worker. Starts the .NET WebAssembly runtime (tools/RoadGenWasm, its _framework/ beside the page),
// builds the traffic-lights test region into the runtime's in-memory file system, times it and posts the JSON export back.
//   in:  { cmd: "build", blocks: number, verbose: boolean }
//   out: { type: "log", line } ... { type: "done", summary, json: ArrayBuffer, states: ArrayBuffer, startup: number } | { type: "error", message }

type Msg = { cmd: "build"; blocks: number; verbose: boolean };

const post = (m: unknown, transfer: Transferable[] = []) => (self as unknown as Worker).postMessage(m, transfer);

let bench: any = null;
let startup = 0;

async function start(): Promise<any> {
  if (bench) return bench;
  const t0 = performance.now();
  const url = new URL("../_framework/dotnet.js", import.meta.url).href;
  const { dotnet } = await import(url);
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
    const summary: string = b.Run("/bench", e.data.blocks, e.data.verbose);
    const json: Uint8Array = b.Json();
    const states: Uint8Array = b.States();
    // copies out of the runtime's heap, handed over without another copy
    const jb = json.slice().buffer, sb = states.slice().buffer;
    post({ type: "done", summary, json: jb, states: sb, startup }, [jb, sb]);
  } catch (err) {
    post({ type: "error", message: String((err as Error)?.stack ?? err) });
  }
};
