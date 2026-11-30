// #2109: the traffic simulation (../sim/) carried across one of the editor's live rebuilds. A rebuild gives a new region and lane
// graph; the lanes RoadGen did not touch come back with the same geometry under other indices. The new simulation starts on the
// old one's clock (the lights stay in phase), and keeps every car on a lane whose geometry is unchanged, at the same place and speed,
// with its destination found again by its endpoint. A car on a junction lane is dropped: the zones it holds there are not carried
// (a fresh simulation claims them again before a car enters), so it could meet a car the new one lets in. So is a car whose tail is
// still on the lane before (its body there is not carried). `Simulation.adopt` (#2101) puts each kept one on its lane at once, so
// the generators see it. Riders, walkers and trams are carried the same way. Dropped ones are counted; the generators refill the roads.

import type { Graph, Lane } from "../sim/graph.ts";
import { Simulation } from "../sim/sim.ts";

export interface Carried { sim: Simulation; kept: number; dropped: number; why: Record<string, number> }

/** A lane's identity across builds: its kind and its points to the centimetre. */
export function laneKey(l: Lane): string {
  let k = l.kind + (l.junction ? "j" : "") + ":";
  for (let i = 0; i < l.pts.length; i++) k += Math.round(l.pts[i] * 100) + ",";
  return k;
}

export function carryOver(old: Simulation, graph: Graph, seed: number): Carried {
  const sim = new Simulation(graph, seed, { start: old.t });
  const lanes = new Map<string, number>();
  graph.lanes.forEach((l, i) => lanes.set(laneKey(l), i));
  const dests = new Map<number, number>();
  graph.destinations.forEach((d, i) => dests.set(d.endpoint.id, i));
  const why: Record<string, number> = {};
  const drop = (reason: string) => { why[reason] = (why[reason] ?? 0) + 1; };
  for (const c of old.cars) {
    const was = old.graph.lanes[c.lane];
    if (was.junction) { drop("on a junction lane"); continue; }
    const lane = lanes.get(laneKey(was));
    if (lane === undefined) { drop("its lane was rebuilt"); continue; }
    if (c.s < c.len + 1) { drop("its tail is on the lane before"); continue; }
    const dest = dests.get(old.graph.destinations[c.dest].endpoint.id);
    if (dest === undefined || !isFinite(graph.destinations[dest].cost[lane])) { drop("its destination is gone or out of reach"); continue; }
    sim.adopt(c, lane, dest);
  }
  // the counts go on across rebuilds (the page shows them, the checks read the red runs)
  const a = old.stats, b = sim.stats;
  b.spawned = a.spawned; b.arrived = a.arrived; b.lost = a.lost; b.noWay = a.noWay; b.dropped = a.dropped; b.rerouted = a.rerouted;
  b.changes = a.changes; b.longestStill = a.longestStill; b.longestWho = a.longestWho; b.halts = a.halts;
  for (const m of Object.keys(a.made)) { b.made[+m] = a.made[+m]; b.done[+m] = a.done[+m]; }
  for (const m of Object.keys(a.yieldSeconds)) b.yieldSeconds[+m] = a.yieldSeconds[+m];
  b.tramTrips.push(...a.tramTrips);
  b.redRuns.push(...a.redRuns);
  const dropped = old.cars.length - sim.cars.length;
  return { sim, kept: sim.cars.length, dropped, why };
}
