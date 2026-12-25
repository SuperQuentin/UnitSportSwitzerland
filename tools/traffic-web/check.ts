// #2061's check: the page's light states (src/signals.ts) against .NET's SignalPlan.State for every group at a few times
// (signal_states.json, written beside region.json by RoadGen --export-json / --region-bench and by the wasm build).
//   node tools/traffic-web/check.ts <dir with region.json and signal_states.json> [<other dir: its region.json must be byte-identical>]
import { readFileSync } from "node:fs";
import { createHash } from "node:crypto";
import { join } from "node:path";
import { approachBars, buildLayers } from "./src/plan.ts";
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
// #2756: each lit lane's bar before the stop line lies on the lane the cars drive there (the car graph's, where it stops)
let bars = 0, off = 0;
for (const l of (region.laneGraph ?? region.carGraph)?.lanes ?? []) {
  const a = l.stop ? region.approaches[l.stop.approach] : undefined;
  if (!l.stop || !a || l.kind !== "road" || a.lanes[l.stop.lane]?.kind !== "car") continue;
  let i = 2, left = l.stop.at;
  const p = l.points;
  const d = (k: number) => Math.hypot(p[k] - p[k - 2], p[k + 1] - p[k - 1]);
  while (i + 2 < p.length && left > d(i)) { left -= d(i); i += 2; }
  const f = d(i) > 0 ? left / d(i) : 0;
  const x = p[i - 2] + (p[i] - p[i - 2]) * f, y = p[i - 1] + (p[i + 1] - p[i - 1]) * f;
  // across the arm only: the graph's stop may lie a little along the lane from the approach's
  const { from } = approachBars(a)[l.stop.lane];
  const e = Math.abs((x - from[0]) * -Math.sin(a.heading) + (y - from[1]) * Math.cos(a.heading));
  bars++;
  if (e > 1) { if (off++ < 20) console.log(`  approach ${l.stop.approach} lane ${l.stop.lane}: its bar is ${e.toFixed(2)} m beside the lane`); bad++; }
}
console.log(`[check] light bars: ${bars} car lanes, ${off} bars off their lane`);
if (bars === 0 && (region.laneGraph ?? region.carGraph) && region.signals.length > 0) { console.log("  no lane to hold a bar against"); bad++; }
// #2759: the islands (a roundabout's centre, splitter islands) are filled after the asphalt, or it hides them
class Path { at: string[] = []; moveTo(x: number, y: number) { this.at.push(`${x},${y}`); } lineTo() { } closePath() { } }
(globalThis as any).Path2D = Path;
const layers = buildLayers(region);
const holds = (i: number, p: number[], t: number[]) => (layers[i].path as unknown as Path).at.includes(`${p[t[0] * 2]},${-p[t[0] * 2 + 1]}`);
const asphalt = layers.reduce((last, l, i) => l.fill === "#5d6168" ? i : last, -1);
let islands = 0, hidden = 0;
for (const a of region.plan.areas) if (a.type === "island" || a.type === "splitterIsland") {
  islands++;
  if (!layers.some((l, i) => l.fill && i > asphalt && holds(i, a.points, a.triangles))) hidden++;
}
console.log(`[check] islands: ${islands}, ${hidden} hidden under the asphalt`);
bad += hidden;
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
