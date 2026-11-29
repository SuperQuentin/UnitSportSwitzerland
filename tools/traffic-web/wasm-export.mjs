// #2085: the wasm build's JSON export of a region already built natively (its .road tiles and side files copied into the runtime's
// in-memory file system, then Export): seconds instead of building the region in wasm, to check the export native vs wasm with
// check.ts. Use an interpreted build (build.sh without AOT, 2 min): the export is the same IL.
//   node tools/traffic-web/wasm-export.mjs <site dir with _framework/> <native region dir> <out dir>
//   node tools/traffic-web/check.ts <out dir> <native export dir>
import { readdirSync, readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
const [site, region, out] = process.argv.slice(2);
const { dotnet } = await import(pathToFileURL(resolve(site, "_framework", "dotnet.js")).href);
const runtime = await dotnet.withModuleConfig({ exportedRuntimeMethods: ["FS"] }).create();
runtime.setModuleImports("roadgen", { log: (line) => console.log(line) });
const FS = runtime.Module.FS;
FS.mkdir("/region");
let n = 0;
for (const f of readdirSync(region)) if (/^roads_.*\.road$|^manifest\.json$|^places\.json$|^traffic_endpoints\.tsv$/.test(f)) { FS.writeFile("/region/" + f, readFileSync(join(region, f))); n++; }
console.log(`[wasm] ${n} files into /region`);
const bench = (await runtime.getAssemblyExports("RoadGenWasm")).UnitSport.Tools.RoadGenWasm.Bench;
const t0 = performance.now();
console.log(bench.Export("/region"));
console.log(`[wasm] export in ${((performance.now() - t0) / 1000).toFixed(1)} s`);
mkdirSync(out, { recursive: true });
writeFileSync(join(out, "region.json"), bench.Json());
writeFileSync(join(out, "signal_states.json"), bench.States());
process.exit(0);
