// #2061's check: the page's light states (src/signals.ts) against .NET's SignalPlan.State for every group at a few times
// (signal_states.json, written beside region.json by RoadGen --export-json / --region-bench and by the wasm build).
//   node tools/traffic-web/check.ts <dir with region.json and signal_states.json> [<other dir: its region.json must be byte-identical>]
import { readFileSync } from "node:fs";
import { createHash } from "node:crypto";
import { join } from "node:path";
import { stateAt } from "./src/signals.ts";
import type { Region } from "./src/region.ts";

const [dir, other] = process.argv.slice(2);
if (!dir) { console.error("usage: node check.ts <dir> [<other dir>]"); process.exit(1); }
const bytes = readFileSync(join(dir, "region.json"));
const region = JSON.parse(bytes.toString("utf8")) as Region;
const states = JSON.parse(readFileSync(join(dir, "signal_states.json"), "utf8")) as { states: [number, number, number, string][] };
let bad = 0;
const groups = new Set<string>();
for (const [k, g, t, want] of states.states) {
  groups.add(`${k}/${g}`);
  const got = stateAt(region.signals[k], g, t);
  if (got !== want) {
    if (bad < 20) console.log(`  signal ${k} (${region.signals[k].name}) group ${g} at t=${t}: page ${got}, .NET ${want}`);
    bad++;
  }
}
console.log(`[check] light states: ${states.states.length} samples over ${groups.size} groups of ${region.signals.length} signals, ${bad} differ`);
const sha = createHash("sha256").update(bytes).digest("hex");
console.log(`[check] ${join(dir, "region.json")}: ${bytes.length} bytes, sha256 ${sha}`);
if (other) {
  const b = readFileSync(join(other, "region.json"));
  const same = Buffer.compare(bytes, b) === 0;
  console.log(`[check] ${join(other, "region.json")}: ${b.length} bytes, sha256 ${createHash("sha256").update(b).digest("hex")}: ${same ? "byte-identical" : "DIFFERENT"}`);
  if (!same) bad++;
}
console.log(bad === 0 ? "[check] RESULT: ok" : `[check] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
