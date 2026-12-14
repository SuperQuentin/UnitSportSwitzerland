// #2061: the wasm build's bench outside a browser, in Node (V8, the engine Chrome runs the worker on): the test region built
// into the runtime's in-memory file system, timed, its JSON written out to compare with a native build's.
//   node tools/traffic-web/node-bench.mjs <site dir with _framework/> <out dir> [blocks]
import { writeFileSync, mkdirSync } from "node:fs";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";

const [site, out, blocks = "3"] = process.argv.slice(2);
if (!site || !out) { console.error("usage: node node-bench.mjs <site dir> <out dir> [blocks]"); process.exit(1); }
const { dotnet } = await import(pathToFileURL(resolve(site, "_framework", "dotnet.js")).href);
const started = performance.now();
const runtime = await dotnet.create();
console.log(`[node] runtime up in ${((performance.now() - started) / 1000).toFixed(2)} s`);
runtime.setModuleImports("roadgen", { log: (line) => console.log(line) });
const exports = await runtime.getAssemblyExports("RoadGenWasm");
const bench = exports.UnitSport.Tools.RoadGenWasm.Bench;
const summary = bench.Run("/bench", Number(blocks), false);
console.log(summary);
mkdirSync(out, { recursive: true });
writeFileSync(join(out, "region.json"), bench.Json());
writeFileSync(join(out, "signal_states.json"), bench.States());
process.exit(summary.includes("RESULT: ok") ? 0 : 2);
