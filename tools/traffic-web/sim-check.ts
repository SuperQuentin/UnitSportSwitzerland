// #2085, #2101: the traffic simulation's checks (src/sim/), headless in node on a region.json of schema 3 (2: cars only):
//   node tools/traffic-web/sim-check.ts <dir with region.json | region.json> [--minutes 10] [--seed 1] [--rate 1] [--still-limit S]
// Per mode (cars, riders, walkers, trams):
// - no two bodies overlap (every simulated second): every pair of modes but walkers with walkers or riders (they pass each other on
//   sidewalks and paths), a tram by its sections;
// - no mover crosses a stop line on red (or red and amber); no walker steps onto a lit crossing at red; a rider turning right on red
//   where its arm allows it is not running it;
// - every lit junction passes cars in every phase of 5 s and more that gives a car group green, and every fed group of every mode
//   passes its movers (car heads cars, bike groups riders, pedestrian heads walkers, tram groups trams);
// - cars give way to walkers and riders (they stand for them somewhere: their zones' rule), and to trams where there are trams;
// - trams keep to their headway roughly: each generator makes about its trams, none waits long to start, each trip within its time;
// - no gridlock: no mover stands longer than --still-limit s at any time (default four of the longest cycle; a tram at its stop is
//   not standing), times the measured saturation of the stop line it waits for where more come to it than it passes (an
//   oversaturated approach's queue grows with the run: a real capacity limit, reported, not a gridlock; a line that passes nothing
//   gets no allowance), and the movers arrive as fast as they come in the last half (85 %);
// - the same seed gives the same positions (two runs of 2 minutes), another seed others.
import { readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import { BUS, CAR, MODE_NAMES, MODE_OF, RIDER, TRAM, WALKER, buildGraph, driven, project, usable as usableBy } from "./src/sim/graph.ts";
import type { Mode } from "./src/sim/graph.ts";
import { Simulation } from "./src/sim/sim.ts";
import type { Car } from "./src/sim/sim.ts";
import type { Region } from "./src/region.ts";
import { RULES_BY_NAME } from "./src/region.ts";

const args = process.argv.slice(2);
const opt = (name: string, def: number) => { const i = args.indexOf(name); return i >= 0 ? Number(args[i + 1]) : def; };
const path = args[0];
if (!path) { console.error("usage: node sim-check.ts <dir|region.json> [--minutes N] [--seed N] [--rate X] [--still-limit S]"); process.exit(1); }
const file = statSync(path).isDirectory() ? join(path, "region.json") : path;
const region = JSON.parse(readFileSync(file, "utf8")) as Region;
// --rules <profile> (#2228): the region driven under another profile's rules (a Swiss test region under Ontario's)
{
  const i = args.indexOf("--rules");
  if (i >= 0) {
    const r = RULES_BY_NAME[args[i + 1]];
    if (!r) { console.error(`--rules ${args[i + 1]}: not a profile (${Object.keys(RULES_BY_NAME).join(", ")})`); process.exit(1); }
    region.rules = r;
  }
}
const minutes = opt("--minutes", 10), seed = opt("--seed", 1), rate = opt("--rate", 1);
// --clock "We 14:30" (#2265): the local time the run starts at, which timed turn bans are read by (default Monday 08:00, a rush hour)
const clock0 = (() => {
  const i = args.indexOf("--clock");
  if (i < 0) return undefined;
  const m = /^(Mo|Tu|We|Th|Fr|Sa|Su) (\d{1,2}):(\d{2})$/.exec(args[i + 1] ?? "");
  if (!m) { console.error(`--clock ${args[i + 1]}: want "Mo 08:00"`); process.exit(1); }
  return { day: ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"].indexOf(m[1]), minute: Number(m[2]) * 60 + Number(m[3]) };
})();
// --bans N (#2265): fail unless at least N cars routed round one at a timed turn ban in force
const bansWanted = opt("--bans", 0);
// --arrows N (#2265): fail unless at least N cars turned on a dark arrow and N on an arrow's green (protected)
const arrowsWanted = opt("--arrows", 0);
const stillLimit = opt("--still-limit", 4 * Math.max(60, ...region.signals.map(s => s.cycle)));
const MODES: Mode[] = [CAR, RIDER, WALKER, TRAM, BUS];
const name = (m: number) => MODE_NAMES[m];

let clock = performance.now();
const graph = buildGraph(region);
const lanes = graph.lanes;
const per = (f: (m: Mode) => number | string) => MODES.map(m => `${f(m)} ${name(m)}`).join(", ");
console.log(`[sim-check] ${file}: ${lanes.length} lanes (${per(m => lanes.filter(l => l.modes & m).length)}), ${graph.zoneCount} conflict zones, `
  + `generators ${per(m => graph.generators.filter(g => g.mode === m).length)} (${per(m => Math.round(graph.generators.filter(g => g.mode === m).reduce((a, g) => a + g.perSecond * 60, 0) * 10) / 10)} a minute), `
  + `${graph.destinations.length} destinations; graph in ${((performance.now() - clock) / 1000).toFixed(2)} s`);
let bad = 0;
const fail = (msg: string) => { console.log(`  FAIL ${msg}`); bad++; };
// an endpoint with no lane of its mode within 30 m at all (an imported corner without a sidewalk) is the data's, noted; one with lanes
// near but none its way is a snapping fault
const bare = (id: number) => { const e = region.endpoints.find(x => x.id === id)!; const m = MODE_OF[e.mode];
  return !lanes.some(l => (l.modes & m) && l.kind !== "tie" && l.kind !== "island" && project(l, e.at[0], e.at[1]).dist <= 30); };
const unsnapped = [...new Set(graph.unsnapped)];
const noLanes = unsnapped.filter(bare), missed = unsnapped.filter(id => !bare(id));
if (noLanes.length > 0) console.log(`  note: endpoints with no lane of their mode within 30 m: ${noLanes.join(", ")}`);
if (missed.length > 0) fail(`endpoints on no lane: ${missed.join(", ")}`);
for (const g of graph.generators) {
  const reach = g.shares.filter(s => g.spots.some(p => isFinite(graph.destinations[s.dest].cost[p.lane])));
  if (reach.length < g.shares.length)
    console.log(`  note: ${name(g.mode)} generator ${g.endpoint.id} (${g.endpoint.junction} ${g.endpoint.arm}) reaches ${reach.length} of its ${g.shares.length} destinations`);
}

// ---- overlaps ----
const checked = (a: Mode, b: Mode) => !(a === WALKER && (b === WALKER || b === RIDER) || b === WALKER && a === RIDER);
function overlaps(sim: Simulation): [number, number][] {
  const bodies = sim.cars.map(c => sim.body(c));
  const cell = new Map<string, number[]>();
  const C = 8;
  bodies.forEach((b, i) => {
    for (const part of b.parts) {
      const x = (part[0] + part[4]) / 2, y = (part[1] + part[5]) / 2;
      const k = `${Math.floor(x / C)},${Math.floor(y / C)}`;
      const list = cell.get(k) ?? cell.set(k, []).get(k)!;
      if (list[list.length - 1] !== i) list.push(i);
    }
  });
  // shrunk 5 % toward each box's centre: touching is not overlapping
  const shrink = (p: number[]) => {
    const cx = (p[0] + p[4]) / 2, cy = (p[1] + p[5]) / 2, q = p.slice();
    for (let i = 0; i < 4; i++) { q[i * 2] += (cx - q[i * 2]) * 0.05; q[i * 2 + 1] += (cy - q[i * 2 + 1]) * 0.05; }
    return q;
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
  const shrunk = bodies.map(b => b.parts.map(shrink));
  const out: [number, number][] = [];
  const done = new Set<string>();
  for (const [k, list] of cell) {
    const [cx, cy] = k.split(",").map(Number);
    const near: number[] = [];
    for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) for (const j of cell.get(`${cx + dx},${cy + dy}`) ?? []) near.push(j);
    for (const i of list)
      for (const j of near) {
        if (j <= i) continue;
        const key = `${i},${j}`;
        if (done.has(key)) continue;
        done.add(key);
        const ci = sim.cars[i], cj = sim.cars[j];
        if (!checked(ci.mode, cj.mode)) continue;
        if (shrunk[i].some(a => shrunk[j].some(b => !sep(a, b)))) out.push([i, j]);
      }
  }
  return out;
}

// ---- the long run ----
clock = performance.now();
const sim = new Simulation(graph, seed, { rate, clock: clock0 });
const steps = Math.round(minutes * 60 / sim.dt), perSecond = Math.round(1 / sim.dt);
const pairCount = new Map<string, number>();
// overlap samples per pair of lanes (the same few places make most of them)
const lanePairs = new Map<string, number>();
let overlapCount = 0, maxCars = 0;
const firstOverlaps: string[] = [];
let halfSpawned = 0, halfArrived = 0;
// per stop lane: movers that came onto it and that left it; per mover: the longest it stood and the stop line it waited for
const lastLane = new Map<number, number>(), cameTo = new Map<number, number>(), leftFrom = new Map<number, number>();
const worst = new Map<number, { still: number; stop: number; who: string }>();
const stopOf = (c: Car): number => { if (lanes[c.lane].stop) return c.lane; for (const p of c.plan) if (lanes[p].stop) return p; return -1; };
for (let i = 1; i <= steps; i++) {
  sim.step();
  for (const c of sim.cars) {
    const was = lastLane.get(c.id);
    if (was !== c.lane) {
      if (was !== undefined && lanes[was].stop) leftFrom.set(was, (leftFrom.get(was) ?? 0) + 1);
      if (lanes[c.lane].stop) cameTo.set(c.lane, (cameTo.get(c.lane) ?? 0) + 1);
      lastLane.set(c.id, c.lane);
    }
    if (c.still > 60 && c.why !== "halt" && c.still > (worst.get(c.id)?.still ?? 0))
      worst.set(c.id, { still: c.still, stop: stopOf(c), who: `${name(c.mode)} ${c.id} on lane ${c.lane} s ${c.s.toFixed(1)}, why ${c.why}` });
  }
  maxCars = Math.max(maxCars, sim.cars.length);
  if (i === Math.floor(steps / 2)) { halfSpawned = sim.stats.spawned; halfArrived = sim.stats.arrived + sim.stats.lost; }
  if (i % perSecond === 0) {
    const o = overlaps(sim);
    overlapCount += o.length;
    for (const [a, b] of o) {
      const ca = sim.cars[a], cb = sim.cars[b];
      const key = [name(ca.mode), name(cb.mode)].sort().join("/");
      pairCount.set(key, (pairCount.get(key) ?? 0) + 1);
      const lp = ca.lane < cb.lane ? `${ca.lane} ${lanes[ca.lane].kind} / ${cb.lane} ${lanes[cb.lane].kind}` : `${cb.lane} ${lanes[cb.lane].kind} / ${ca.lane} ${lanes[ca.lane].kind}`;
      lanePairs.set(lp, (lanePairs.get(lp) ?? 0) + 1);
      // (the first three of each pair of modes)
      if (firstOverlaps.filter(x => x.includes(`[${key}]`)).length < 3)
        firstOverlaps.push(`[${key}] t=${sim.t.toFixed(1)} ${name(ca.mode)} ${ca.id} (lane ${ca.lane} ${lanes[ca.lane].kind} s ${ca.s.toFixed(1)}) and ${name(cb.mode)} ${cb.id} (lane ${cb.lane} ${lanes[cb.lane].kind} s ${cb.s.toFixed(1)})`);
    }
  }
}
const wall = (performance.now() - clock) / 1000;
const st = sim.stats;
console.log(`[sim-check] seed ${seed}, ${minutes} simulated min at rate ${rate} in ${wall.toFixed(1)} s (${(minutes * 60 / wall).toFixed(0)}x real time): `
  + `made ${per(m => st.made[m])}; arrived ${per(m => st.done[m])}; on the roads ${per(m => sim.count(m))} (at most ${maxCars} in all); `
  + `waiting to start ${per(m => sim.waiting(m))}; ${st.dropped} dropped by full generator queues, ${st.lost} lost, ${st.noWay} with no way, ${st.rerouted} rerouted, `
  + `${st.changes} lane changes, ${st.halts} tram stops served`);

console.log(`[sim-check] overlaps: ${overlapCount} (pairs over the per-second samples${pairCount.size ? ": " + [...pairCount].map(([k, n]) => `${k} ${n}`).join(", ") : ""})`);
for (const s of firstOverlaps) console.log(`  ${s}`);
if (lanePairs.size > 0) console.log(`  by lanes (${lanePairs.size} pairs): ${[...lanePairs].sort((a, b) => b[1] - a[1]).slice(0, 10).map(([k, n]) => `${k}: ${n}`).join("; ")}`);
if (overlapCount > 0) fail(`${overlapCount} overlapping pairs`);

const runs = (m: Mode) => st.redRuns.filter(r => r.mode === m);
console.log(`[sim-check] red runs: ${per(m => runs(m).length)}; crossings counted ${per(m => st.crossings.filter(c => c.mode === m).length)}`);
// (#2228) turns on red where the rules allow them: some there, and none under rules that do not
// (#2228) stop signs and turn-taking junctions: two crossing ways never inside together
console.log(`[sim-check] stop signs: ${st.signStops} stops; turn-taking junctions: ${sim.turnSiteCount}, ${st.turnArrivals} arrivals, ${st.turnClashes} steps with crossing ways inside together`);
if (sim.pxoCount > 0) {
  // #2228: at a PXO the cars wait at the yield line until the walker has left the roadway (HTA s. 140(1)(c))
  console.log(`[sim-check] pedestrian crossovers: ${sim.pxoCount}, ${st.pxoHolds} car steps held at a yield line, ${st.pxoPasses} car steps over one with a walker on it`);
  if (st.pxoPasses > 0) fail(`${st.pxoPasses} car steps over a PXO with a walker on its crosswalk`);
}
if (st.turnClashes > 0) fail(`${st.turnClashes} steps with two crossing ways inside a turn-taking junction`);
console.log(`[sim-check] turns on red (${graph.region.rules?.profile ?? "switzerland"}): ${st.redTurns}`);
{
  const c = sim.clock, days = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];
  const banned = graph.lanes.filter(l => l.src.control?.bans).length;
  if (banned > 0 || bansWanted > 0)
    console.log(`[sim-check] timed turn bans (#2265): ${banned} junction lanes under one, from ${days[c.day]} ${String(Math.floor(c.minute / 60)).padStart(2, "0")}:${String(c.minute % 60).padStart(2, "0")}, ${st.timedBanTurns} cars routed round one, ${st.timedBanClosed} set off for another destination while one closed the only way, ${st.timedBanRuns} banned turns taken`);
  if (st.timedBanTurns + st.timedBanClosed < bansWanted) fail(`${st.timedBanTurns + st.timedBanClosed} cars routed round or away from a timed ban (want ${bansWanted})`);
  if (st.timedBanRuns > 0) fail(`${st.timedBanRuns} cars took a turn a timed ban forbade while they had a lawful way`);
}
{
  // #2265: turn arrows: protected on their green (a shared head's arrow, a BRT left's own head), permissive on a dark one
  const arrowCrossings = (own: boolean) => st.crossings.filter(x => {
    const gr = graph.signals[x.signal].groups[x.group];
    return x.mode === CAR && (gr.kind === "leftArrow" || gr.kind === "rightArrow") && !!gr.ownHead === own && x.aspect === "green";
  }).length;
  const shared = arrowCrossings(false), own = arrowCrossings(true);
  if (shared + own + st.darkTurns > 0 || arrowsWanted > 0)
    console.log(`[sim-check] turn arrows (#2265): ${shared} turns on a shared arrow's green, ${own} on a BRT left's own head, ${st.darkTurns} on a dark arrow (permissive, giving way)`);
  if (st.darkTurns < arrowsWanted) fail(`${st.darkTurns} turns on a dark arrow (want ${arrowsWanted})`);
  if (shared + own < arrowsWanted) fail(`${shared + own} turns on an arrow's green (want ${arrowsWanted})`);
}
if (st.signedRedTurns > 0) fail(`${st.signedRedTurns} turns on red from an arm signed NO TURN ON RED`);
if (!(graph.region.rules?.rightTurnOnRed ?? false) && st.redTurns > 0) fail(`${st.redTurns} turns on red under rules without them`);
for (const r of st.redRuns.slice(0, 8)) console.log(`  ${name(r.mode)} ${r.car} at t=${r.t.toFixed(1)}: signal ${r.signal} (${graph.signals[r.signal].name}) group ${r.group} ${r.aspect}`);
if (st.redRuns.length > 0) fail(`${st.redRuns.length} stop lines crossed on red`);
if (st.lost > 0) fail(`${st.lost} movers lost (a lane with no way on)`);

// every lit junction: its car phases pass cars, and every fed group of every mode its movers
const kindsOf: Record<number, Set<string>> = { 1: new Set(["car", "leftArrow", "rightArrow"]), 2: new Set(["bike"]), 4: new Set(["pedestrian"]), 8: new Set(["tram"]), 16: new Set(["bus"]) };
let phases = 0, passed = 0, short = 0, shortPassed = 0;
const missing: string[] = [];
const groups: Record<number, [number, number]> = { 1: [0, 0], 2: [0, 0], 4: [0, 0], 8: [0, 0], 16: [0, 0] };
const groupMissing: string[] = [];
// a group is fed when one of its lanes is on a way a generator of the mode can take to one of its destinations: reachable from a
// generator's spots (over the joins, and lane changes for cars) and with a way on to a destination (an imported area's edge has
// lights on arms no generator feeds: noted, not failed)
const usable: Record<number, Set<number>> = {};
for (const m of MODES) {
  const seen = new Set<number>(), stack: number[] = [];
  for (const gen of graph.generators) if (gen.mode === m) for (const s of gen.spots) stack.push(s.lane);
  while (stack.length) {
    const i = stack.pop()!;
    if (seen.has(i)) continue;
    seen.add(i);
    const l = lanes[i];
    for (const n of l.next) if (usableBy(lanes[n].modes, m)) stack.push(n);
    if (driven(m)) for (const s of [l.left, l.right]) if (s >= 0 && usableBy(lanes[s].modes, m)) stack.push(s);
  }
  usable[m] = new Set([...seen].filter(i => graph.destinations.some(d => d.mode === m && isFinite(d.cost[i]))));
}
const turnsOnRed = graph.region.rules?.rightTurnOnRed ?? false;
const unusable: string[] = [];
graph.signals.forEach((sg, k) => {
  // (a mid-block light's groups by the stop lanes reading them)
  const lit = lanes.map(l => l.stopLit ?? l);
  const of = (m: Mode) => lit.filter(l => l.signal === k && l.group >= 0 && l.modes & m && kindsOf[m].has(sg.groups[l.group].kind));
  const fed = (m: Mode) => {
    const all = of(m), used = new Set(all.filter(l => usable[m].has(l.id)).map(l => l.group));
    for (const gi of new Set(all.map(l => l.group))) if (!used.has(gi)) unusable.push(`${sg.name || "signal " + k} group ${gi} (${name(m)})`);
    return used;
  };
  const carFed = fed(CAR);
  for (const ph of sg.phases) {
    const green = ph.green.filter(g => carFed.has(g));
    if (green.length === 0) continue;
    const ok = st.crossings.some(c => c.mode === CAR && c.signal === k && green.includes(c.group) && c.cycleTime >= ph.from && c.cycleTime < ph.to);
    const what = `${sg.name || "signal " + k} ${ph.from}-${ph.to} s (groups ${green.join(", ")})`;
    if (ph.to - ph.from < 5) { short++; if (ok) shortPassed++; continue; }
    phases++;
    if (ok) passed++; else missing.push(what);
  }
  for (const m of MODES)
    for (const gi of fed(m)) {
      groups[m][0]++;
      // (#2228: where the rules allow turning on red, a right-turn group whose cars all went on red before its arrow has passed them)
      if (st.crossings.some(c => c.mode === m && c.signal === k && c.group === gi
        && (c.aspect !== "red" && c.aspect !== "redAmber" || turnsOnRed && m === CAR && c.aspect === "red"))) groups[m][1]++;
      else groupMissing.push(`${sg.name || "signal " + k} group ${gi} (${sg.groups[gi].kind}, ${name(m)})`);
    }
});
if (unusable.length > 0) console.log(`  note: groups on no generator's way to a destination (not checked): ${[...new Set(unusable)].slice(0, 10).join("; ")}${unusable.length > 10 ? "; ..." : ""}`);
console.log(`[sim-check] lit junctions (${graph.signals.length}): ${passed} of ${phases} car phases of 5 s and more passed cars (slices under 5 s: ${shortPassed} of ${short}); `
  + `fed groups passed: ${per(m => `${groups[m][1]}/${groups[m][0]}`)}`);
for (const m of missing.slice(0, 8)) console.log(`  none in ${m}`);
for (const m of groupMissing.slice(0, 12)) console.log(`  none on ${m}`);
if (missing.length > 0) fail(`${missing.length} car phases passed no car`);
// (a group whose movers never came: a short run's chance for the slower and sparser modes; failed for cars, reported for the others)
const hardMissing = groupMissing.filter(g => g.endsWith(", car)"));
if (hardMissing.length > 0) fail(`${hardMissing.length} car groups passed no car`);

// cars give way to the other modes
console.log(`[sim-check] cars standing for crossers: ${[RIDER, WALKER, TRAM].map(m => `${name(m)} ${(st.yieldSeconds[m] ?? 0).toFixed(0)} s`).join(", ")}`);
const has = (m: Mode) => graph.generators.some(g => g.mode === m);
for (const m of [RIDER, WALKER] as Mode[]) if (has(m) && (st.yieldSeconds[m] ?? 0) <= 0) fail(`no car ever gave way to a ${name(m)}`);

// trams on their headway
if (has(TRAM)) {
  const trams = graph.generators.filter(g => g.mode === TRAM);
  const due = trams.reduce((a, g) => a + g.perSecond * minutes * 60, 0);
  const trips = st.tramTrips;
  // a trip's time against its length at a third of a street tram's 40 km/h (stops, curves), two minutes, and a cycle at each lit
  // junction it crossed; less the time it stood behind cars on street track (it is as late as the traffic it shares the lane with,
  // as a real one: 250 s behind a queue on the test region's J15 approach)
  const late = trips.filter(t => t.at - t.born - t.queuedShared > t.dist / (40 / 3.6 / 3) + 120 + t.litCycles);
  const queued = trips.reduce((a, t) => a + t.queuedShared, 0);
  console.log(`[sim-check] trams: ${st.made[TRAM]} made of ${due.toFixed(1)} due, ${trips.length} trips done (${trips.map(t => `${(t.at - t.born).toFixed(0)} s for ${t.dist.toFixed(0)} m`).slice(0, 6).join(", ")}${trips.length > 6 ? ", ..." : ""}), `
    + `${queued.toFixed(0)} s queued behind cars on shared track (not counted), ${late.length} late, ${st.halts} stops served, ${sim.waiting(TRAM)} waiting to start at the end`);
  if (st.made[TRAM] < Math.floor(due * 0.6)) fail(`trams made ${st.made[TRAM]} of ${due.toFixed(1)} due`);
  for (const t of late.slice(0, 4)) console.log(`  late: tram from generator ${t.gen} (${graph.generators[t.gen]?.endpoint.junction} ${graph.generators[t.gen]?.endpoint.arm}), made at ${t.born.toFixed(0)} s, ${(t.at - t.born).toFixed(0)} s for ${t.dist.toFixed(0)} m`);
  if (late.length > 0) fail(`${late.length} tram trips far behind their time`);
  if (sim.waiting(TRAM) > trams.length) fail(`${sim.waiting(TRAM)} trams waiting to start`);
}

// buses (#2181): made on their headway, along their bus lanes and through their own groups (checked with the fed groups above)
if (has(BUS)) {
  const buses = graph.generators.filter(g => g.mode === BUS);
  const due = buses.reduce((a, g) => a + g.perSecond * minutes * 60, 0);
  console.log(`[sim-check] buses: ${st.made[BUS]} made of ${due.toFixed(1)} due, ${st.done[BUS]} arrived, ${sim.waiting(BUS)} waiting to start at the end`);
  // (a handful due: three standard deviations of their Poisson count below it, so chance alone does not fail a short run)
  if (st.made[BUS] < Math.floor(Math.min(due * 0.6, due - 3 * Math.sqrt(due)))) fail(`buses made ${st.made[BUS]} of ${due.toFixed(1)} due`);
  if (sim.waiting(BUS) > buses.length) fail(`${sim.waiting(BUS)} buses waiting to start`);
}

// no gridlock: each stander against the limit times its stop line's saturation (more coming than passing), when that line passes
// movers at all
const saturation = (stop: number): number => {
  if (stop < 0) return 1;
  const came = cameTo.get(stop) ?? 0, left = leftFrom.get(stop) ?? 0;
  return left >= minutes ? Math.min(3, Math.max(1, came / left)) : 1;
};
let longest = 0, longestWho = "";
const over: string[] = [];
for (const [, w] of worst) {
  const limit = stillLimit * saturation(w.stop);
  if (w.still > longest) { longest = w.still; longestWho = w.who; }
  if (w.still > limit) over.push(`${w.who}: stood ${w.still.toFixed(0)} s (limit ${limit.toFixed(0)} s)`);
}
const saturated = [...cameTo].filter(([l]) => saturation(l) > 1.05).sort((a, b) => saturation(b[0]) - saturation(a[0]));
if (saturated.length > 0)
  console.log(`[sim-check] oversaturated stop lines (more came than passed): ${saturated.slice(0, 8).map(([l, n]) => `lane ${l}${lanes[l].stop ? ` (${graph.signals[lanes[l].stop!.signal]?.name ?? "unlit"})` : ""} ${n} came, ${leftFrom.get(l) ?? 0} passed, x${saturation(l).toFixed(2)}`).join("; ")}`);
const stuck = sim.stuck(stillLimit);
const lateIn = st.spawned - halfSpawned, lateOut = st.arrived + st.lost - halfArrived;
console.log(`[sim-check] gridlock: the longest a mover stood ${longest.toFixed(0)} s (${longestWho}; limit ${stillLimit.toFixed(0)} s, times its stop line's saturation), ${stuck.length} over the plain limit at the end; last half ${lateIn} made, ${lateOut} arrived (${(100 * lateOut / Math.max(1, lateIn)).toFixed(0)} %)`);
for (const c of stuck.slice(0, 8)) {
  const l = lanes[c.lane];
  console.log(`  ${name(c.mode)} ${c.id} on lane ${c.lane} (${l.kind}) s ${c.s.toFixed(1)}/${l.length.toFixed(1)}, standing ${c.still.toFixed(0)} s, why ${c.why}, claimed ${c.claimed.length}`);
}
for (const o of over.slice(0, 6)) console.log(`  over: ${o}`);
if (over.length > 0) fail(`${over.length} stood over their limit`);
if (lateOut < lateIn * 0.85) fail(`the last half's arrivals fell behind (${lateOut} of ${lateIn})`);

// the same seed, the same run
const fp = (s: number) => { const x = new Simulation(graph, s, { rate }); x.record = false; x.run(120); return x.fingerprint(); };
const a = fp(seed), b = fp(seed), c = fp(seed + 1);
console.log(`[sim-check] determinism: seed ${seed} twice ${a === b ? "identical" : "DIFFERENT"} (${a.length} chars), seed ${seed + 1} ${a === c ? "THE SAME" : "different"}`);
if (a !== b) fail("the same seed gave different positions");
if (a === c) fail("another seed gave the same positions");

console.log(bad === 0 ? "[sim-check] RESULT: ok" : `[sim-check] RESULT: FAILED ${bad}`);
process.exit(bad === 0 ? 0 : 2);
