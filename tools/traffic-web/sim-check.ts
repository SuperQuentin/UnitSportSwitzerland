// #2085: the traffic simulation's checks (src/sim/), headless in node on a region.json of schema 2 or later:
//   node tools/traffic-web/sim-check.ts <dir with region.json | region.json> [--minutes 10] [--seed 1] [--rate 1]
// - no two cars overlap (their bodies, every simulated second);
// - no car crosses a stop line on red (or red and amber);
// - every lit junction passes cars in every phase that gives a car group green (a crossing of a group green in that phase);
// - no gridlock: no car stands longer than --still-limit s at any time (default four of the longest cycle: a car may wait a few
//   cycles where two uncoordinated lights 150 m apart spill back into each other, J5a/J5b; a gridlock never clears), and the cars
//   arrive as fast as they come in the last half (85 %);
// - the same seed gives the same positions (two runs of 2 minutes), another seed others.
import { readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import { buildGraph } from "./src/sim/graph.ts";
import { Simulation } from "./src/sim/sim.ts";
import type { Region } from "./src/region.ts";

const args = process.argv.slice(2);
const opt = (name: string, def: number) => { const i = args.indexOf(name); return i >= 0 ? Number(args[i + 1]) : def; };
const path = args[0];
if (!path) { console.error("usage: node sim-check.ts <dir|region.json> [--minutes N] [--seed N] [--rate X] [--still-limit S]"); process.exit(1); }
const file = statSync(path).isDirectory() ? join(path, "region.json") : path;
const region = JSON.parse(readFileSync(file, "utf8")) as Region;
const minutes = opt("--minutes", 10), seed = opt("--seed", 1), rate = opt("--rate", 1), stillLimit = opt("--still-limit", 4 * Math.max(60, ...region.signals.map(s => s.cycle)));

let clock = performance.now();
const graph = buildGraph(region);
const lanes = graph.lanes;
console.log(`[sim-check] ${file}: ${lanes.length} lanes (${lanes.filter(l => l.kind === "road").length} road, ${lanes.filter(l => l.kind === "path").length} path, ${lanes.filter(l => l.kind === "link").length} link), `
  + `${graph.zoneCount} conflict zones, ${graph.generators.length} car generators (${graph.generators.reduce((a, g) => a + g.perSecond * 60, 0).toFixed(0)} cars/min), `
  + `${graph.destinations.length} destinations; graph in ${((performance.now() - clock) / 1000).toFixed(2)} s`);
let bad = 0;
const fail = (msg: string) => { console.log(`  FAIL ${msg}`); bad++; };
if (graph.unsnapped.length > 0) fail(`endpoints on no lane: ${graph.unsnapped.join(", ")}`);
for (const g of graph.generators) {
  const reach = g.shares.filter(s => g.spots.some(p => isFinite(graph.destinations[s.dest].cost[p.lane])));
  if (reach.length < g.shares.length)
    console.log(`  note: generator ${g.endpoint.id} (${g.endpoint.junction} ${g.endpoint.arm}) reaches ${reach.length} of its ${g.shares.length} destinations`);
}

// ---- the long run ----
function overlaps(sim: Simulation): [number, number][] {
  const bodies = sim.cars.map(c => sim.body(c));
  const cell = new Map<string, number[]>();
  bodies.forEach((b, i) => {
    const k = `${Math.floor(b.x / 8)},${Math.floor(b.y / 8)}`;
    (cell.get(k) ?? cell.set(k, []).get(k)!).push(i);
  });
  const out: [number, number][] = [];
  // shrunk 10 cm all round: touching is not overlapping
  const shrink = (b: ReturnType<Simulation["body"]>) => {
    const c = b.corners.slice();
    for (let i = 0; i < 4; i++) { c[i * 2] += (b.x - c[i * 2]) * 0.05; c[i * 2 + 1] += (b.y - c[i * 2 + 1]) * 0.05; }
    return c;
  };
  const sep = (a: number[], b: number[]) => {
    for (const poly of [a, b])
      for (let i = 0; i < 4; i++) {
        const j = (i + 1) % 4, nx = -(poly[j * 2 + 1] - poly[i * 2 + 1]), ny = poly[j * 2] - poly[i * 2];
        let amin = Infinity, amax = -Infinity, bmin = Infinity, bmax = -Infinity;
        for (let k = 0; k < 4; k++) { const p = a[k * 2] * nx + a[k * 2 + 1] * ny; amin = Math.min(amin, p); amax = Math.max(amax, p); }
        for (let k = 0; k < 4; k++) { const p = b[k * 2] * nx + b[k * 2 + 1] * ny; bmin = Math.min(bmin, p); bmax = Math.max(bmax, p); }
        if (amax < bmin || bmax < amin) return true;
      }
    return false;
  };
  const shrunk = bodies.map(shrink);
  bodies.forEach((b, i) => {
    const cx = Math.floor(b.x / 8), cy = Math.floor(b.y / 8);
    for (let dx = -1; dx <= 1; dx++)
      for (let dy = -1; dy <= 1; dy++)
        for (const j of cell.get(`${cx + dx},${cy + dy}`) ?? []) {
          if (j <= i) continue;
          if (Math.hypot(bodies[j].x - b.x, bodies[j].y - b.y) > 5) continue;
          if (!sep(shrunk[i], shrunk[j])) out.push([i, j]);
        }
  });
  return out;
}

clock = performance.now();
const sim = new Simulation(graph, seed, { rate });
const steps = Math.round(minutes * 60 / sim.dt), perSecond = Math.round(1 / sim.dt);
let overlapCount = 0, maxCars = 0, firstOverlaps: string[] = [];
let halfSpawned = 0, halfArrived = 0;
for (let i = 1; i <= steps; i++) {
  sim.step();
  maxCars = Math.max(maxCars, sim.cars.length);
  if (i === Math.floor(steps / 2)) { halfSpawned = sim.stats.spawned; halfArrived = sim.stats.arrived + sim.stats.lost; }
  if (i % perSecond === 0) {
    const o = overlaps(sim);
    overlapCount += o.length;
    for (const [a, b] of o) if (firstOverlaps.length < 8) {
      const ca = sim.cars[a], cb = sim.cars[b];
      firstOverlaps.push(`t=${sim.t.toFixed(1)} car ${ca.id} (lane ${ca.lane} ${lanes[ca.lane].kind} s ${ca.s.toFixed(1)}) and car ${cb.id} (lane ${cb.lane} ${lanes[cb.lane].kind} s ${cb.s.toFixed(1)})`);
    }
  }
}
const wall = (performance.now() - clock) / 1000;
const st = sim.stats;
console.log(`[sim-check] seed ${seed}, ${minutes} simulated min at rate ${rate} in ${wall.toFixed(1)} s (${(minutes * 60 / wall).toFixed(0)}x real time): `
  + `${st.spawned} cars made, ${st.arrived} arrived, ${st.lost} lost, ${sim.cars.length} driving (at most ${maxCars}), ${sim.waiting()} waiting to start, `
  + `${st.dropped} dropped by full generator queues, ${st.noWay} with no way, ${st.rerouted} rerouted, ${st.changes} lane changes, longest standing ${st.longestStill.toFixed(0)} s`);

console.log(`[sim-check] overlaps: ${overlapCount} (car pairs over the per-second samples)`);
for (const s of firstOverlaps) console.log(`  ${s}`);
if (overlapCount > 0) fail(`${overlapCount} overlapping car pairs`);

console.log(`[sim-check] red runs: ${st.redRuns.length}`);
for (const r of st.redRuns.slice(0, 8)) console.log(`  car ${r.car} at t=${r.t.toFixed(1)}: signal ${r.signal} (${graph.signals[r.signal].name}) group ${r.group} ${r.aspect}`);
if (st.redRuns.length > 0) fail(`${st.redRuns.length} stop lines crossed on red`);
if (st.lost > 0) fail(`${st.lost} cars lost (a lane with no way on)`);

// every lit junction: every phase with a car group green passes cars (the plan's phase table: the cycle cut at every interval
// bound), and every car group's green. A slice under 5 s (the tail of one green outlasting another's, a few s each cycle) may see no car by chance in a few cycles: reported
const carKinds = new Set(["car", "leftArrow", "rightArrow"]);
let phases = 0, passed = 0, short = 0, shortPassed = 0, groups = 0, groupsPassed = 0;
const missing: string[] = [], shortMissing: string[] = [], groupMissing: string[] = [];
graph.signals.forEach((sg, k) => {
  const fed = new Set(lanes.filter(l => l.signal === k && l.group >= 0).map(l => l.group));
  for (const ph of sg.phases) {
    const green = ph.green.filter(g => carKinds.has(sg.groups[g].kind) && fed.has(g));
    if (green.length === 0) continue;
    const ok = st.crossings.some(c => c.signal === k && green.includes(c.group) && c.cycleTime >= ph.from && c.cycleTime < ph.to);
    const what = `${sg.name || "signal " + k} ${ph.from}-${ph.to} s (groups ${green.join(", ")})`;
    if (ph.to - ph.from < 5) { short++; if (ok) shortPassed++; else shortMissing.push(what); continue; }
    phases++;
    if (ok) passed++; else missing.push(what);
  }
  for (const gi of fed) {
    if (!carKinds.has(sg.groups[gi].kind)) continue;
    groups++;
    if (st.crossings.some(c => c.signal === k && c.group === gi && c.aspect !== "red" && c.aspect !== "redAmber")) groupsPassed++;
    else groupMissing.push(`${sg.name || "signal " + k} group ${gi} (${sg.groups[gi].kind})`);
  }
});
console.log(`[sim-check] lit junctions (${graph.signals.length}): ${passed} of ${phases} phases of 5 s and more passed cars, ${groupsPassed} of ${groups} car groups; `
  + `slices under 5 s: ${shortPassed} of ${short}${shortMissing.length > 0 ? " (none in " + shortMissing.slice(0, 4).join("; ") + (shortMissing.length > 4 ? "; ..." : "") + ")" : ""}`);
for (const m of missing.slice(0, 12)) console.log(`  none in ${m}`);
for (const m of groupMissing.slice(0, 12)) console.log(`  no car on ${m}`);
if (missing.length > 0) fail(`${missing.length} phases passed no car`);
if (groupMissing.length > 0) fail(`${groupMissing.length} car groups passed no car`);

// no gridlock
const stuck = sim.stuck(stillLimit), longest = sim.stats.longestStill;
const lateIn = st.spawned - halfSpawned, lateOut = st.arrived + st.lost - halfArrived;
console.log(`[sim-check] gridlock: the longest a car stood ${longest.toFixed(0)} s (limit ${stillLimit.toFixed(0)} s), ${stuck.length} over it at the end; last half ${lateIn} made, ${lateOut} arrived (${(100 * lateOut / Math.max(1, lateIn)).toFixed(0)} %)`);
for (const c of stuck.slice(0, 8)) {
  const l = lanes[c.lane];
  console.log(`  car ${c.id} on lane ${c.lane} (${l.kind}, seg ${l.src.segment}, path ${l.src.path}) s ${c.s.toFixed(1)}/${l.length.toFixed(1)}, standing ${c.still.toFixed(0)} s, claimed ${c.claimed.length}, wants side ${c.wantSide}${c.mustChange ? " (must)" : ""}`);
}
if (longest > stillLimit) fail(`a car stood ${longest.toFixed(0)} s (over ${stillLimit.toFixed(0)} s)`);
if (lateOut < lateIn * 0.85) fail(`the last half's arrivals fell behind (${lateOut} of ${lateIn})`);

// the same seed, the same run
const fp = (s: number) => { const x = new Simulation(graph, s, { rate }); x.record = false; x.run(120); return x.fingerprint(); };
const a = fp(seed), b = fp(seed), c = fp(seed + 1);
console.log(`[sim-check] determinism: seed ${seed} twice ${a === b ? "identical" : "DIFFERENT"} (${a.length} chars), seed ${seed + 1} ${a === c ? "THE SAME" : "different"}`);
if (a !== b) fail("the same seed gave different positions");
if (a === c) fail("another seed gave the same positions");

console.log(bad === 0 ? "[sim-check] RESULT: ok" : `[sim-check] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
